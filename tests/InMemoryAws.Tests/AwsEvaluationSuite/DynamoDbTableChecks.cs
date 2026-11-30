using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the control-plane checks (backups, CreateTable validation) repeat in their own helpers: CreateBackup retried while a new
/// table answers <c>ContinuousBackupsUnavailableException</c>, polling a backup until it is
/// <c>AVAILABLE</c>, the paginated ListBackups for one table, the cleanup that deletes a backup
/// (gone is fine), and the <c>ResourceNotFoundException</c> DescribeTable answers for a table a
/// refused CreateTable must not have made.
/// </summary>
public static class DynamoDbTableChecks
{
    /// <summary>
    /// The checks' <c>_first_backup</c> / <c>_create_backup</c> / <c>_take_backup</c>: CreateBackup,
    /// retried up to <paramref name="attempts"/> times while the table answers
    /// <c>ContinuousBackupsUnavailableException</c>, waiting <paramref name="pause"/>(attempt) seconds
    /// between attempts.
    /// </summary>
    public static async Task<BackupDetails> CreateBackupRetrying(
        this IAmazonDynamoDB ddb, string table, string name, int attempts = 8, Func<int, double>? pause = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        pause ??= attempt => Math.Min(Math.Pow(2, attempt), 30);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return (await ddb.CreateBackupAsync(new CreateBackupRequest { TableName = table, BackupName = name })).BackupDetails;
            }
            catch (ContinuousBackupsUnavailableException) when (attempt < attempts - 1)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause(attempt)));
        }
    }

    /// <summary><c>ddb.describe_backup(BackupArn=arn)["BackupDescription"]["BackupDetails"]["BackupStatus"]</c>.</summary>
    public static async Task<string?> BackupStatus(this IAmazonDynamoDB ddb, string arn)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn }))
            .BackupDescription.BackupDetails.BackupStatus?.Value;
    }

    /// <summary>
    /// DescribeBackup every <paramref name="intervalSeconds"/> until the backup is <c>AVAILABLE</c>,
    /// failing with <paramref name="timedOut"/>(last status) once <paramref name="timeoutSeconds"/>
    /// have passed. Returns the backup's description.
    /// </summary>
    public static async Task<BackupDescription> AwaitBackupAvailable(
        this IAmazonDynamoDB ddb, string arn, double timeoutSeconds, Func<string?, string> timedOut, double intervalSeconds = 2)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(timedOut);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
        while (true)
        {
            var description = (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription;
            var status = description.BackupDetails.BackupStatus?.Value;
            if (status == "AVAILABLE")
            {
                return description;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(timedOut(status));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    /// <summary>
    /// Every backup summary ListBackups reports for <paramref name="table"/> (optionally under
    /// <paramref name="backupType"/>), following <c>LastEvaluatedBackupArn</c>.
    /// </summary>
    public static async Task<List<BackupSummary>> ListTableBackups(this IAmazonDynamoDB ddb, string table, string? backupType = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var summaries = new List<BackupSummary>();
        string? start = null;
        while (true)
        {
            var request = new ListBackupsRequest { TableName = table, ExclusiveStartBackupArn = start };
            if (backupType is not null)
            {
                request.BackupType = backupType;
            }

            var page = await ddb.ListBackupsAsync(request);
            summaries.AddRange(page.BackupSummaries ?? []);
            start = page.LastEvaluatedBackupArn;
            if (string.IsNullOrEmpty(start))
            {
                return summaries;
            }
        }
    }

    /// <summary>The checks' <c>_drop_backup</c> cleanup: DeleteBackup, where <c>BackupNotFoundException</c> means already gone.</summary>
    public static Func<Task> DropBackup(IAmazonDynamoDB ddb, string arn) => async () =>
    {
        try
        {
            await ddb.DeleteBackupAsync(new DeleteBackupRequest { BackupArn = arn });
        }
        catch (BackupNotFoundException)
        {
        }
    };

    /// <summary>
    /// The checks' <c>_refusal</c> returning <c>(code, message)</c>: what <paramref name="call"/> was
    /// refused with. A call that succeeds fails the check with <paramref name="accepted"/>(the answer's repr).
    /// </summary>
    public static async Task<(string? Code, string? Message)> RefusalOf<T>(Func<Task<T>> call, Func<string, string> accepted)
        where T : class =>
        (await DynamoDbItemChecks.Refusal(call, accepted)).CodeAndMessage();

    /// <summary>
    /// The checks' <c>_refusal</c> for a request sent as hand-written JSON (<see cref="DynamoDbChecks.DynamoDbRaw"/>):
    /// the .NET SDK sends an enum value in the case of the SDK's constant whenever one matches
    /// (<c>"hash"</c> goes out as <c>HASH</c>), where boto3 sends the string as written. Returns
    /// <c>(code, message)</c>; an accepted request fails the check with <paramref name="accepted"/>(the body).
    /// </summary>
    public static async Task<(string? Code, string? Message)> RawRefusal(
        this FidelityContext ctx, string operation, object body, Func<string, string> accepted)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        var response = await ctx.DynamoDbRaw(operation, System.Text.Json.JsonSerializer.Serialize(body));
        if (response.StatusCode == System.Net.HttpStatusCode.OK)
        {
            throw Fail(accepted(response.Body));
        }

        return (response.ErrorCode, response.ErrorMessage);
    }

    /// <summary>
    /// <c>("ResourceNotFoundException", f"Requested resource not found: Table: {name} not found")</c>:
    /// what DescribeTable answers for a table that doesn't exist.
    /// </summary>
    public static (string Code, string Message) TableNotFound(string name) =>
        ("ResourceNotFoundException", $"Requested resource not found: Table: {name} not found");

    /// <summary>
    /// The checks' <c>_refusal(lambda: ddb.describe_table(TableName=name))</c>: the code and message
    /// of DescribeTable's refusal, failing with the answer when the table exists.
    /// </summary>
    public static async Task<(string? Code, string? Message)> DescribeTableRefusal(this IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var error = await DynamoDbItemChecks.Refusal(
            () => ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name }),
            answer => $"the call was expected to be refused but returned {answer}");
        return error.CodeAndMessage();
    }

    /// <summary>A key schema as boto3 hands it back: <c>[{"AttributeName": ..., "KeyType": ...}]</c>.</summary>
    public static List<Dictionary<string, object?>> KeySchemaDicts(IEnumerable<KeySchemaElement>? schema) =>
        [.. (schema ?? []).Select(k => new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["AttributeName"] = k.AttributeName,
            ["KeyType"] = k.KeyType?.Value,
        })];

    /// <summary>A projection as boto3 hands it back: <c>{"ProjectionType": ..., "NonKeyAttributes": [...]}</c> (absent members left out).</summary>
    public static Dictionary<string, object?> ProjectionDict(Projection? projection)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (projection?.ProjectionType is not null)
        {
            dict["ProjectionType"] = projection.ProjectionType.Value;
        }

        if (projection?.NonKeyAttributes is { } nonKey)
        {
            dict["NonKeyAttributes"] = nonKey;
        }

        return dict;
    }

    /// <summary>
    /// The checks' <c>_await_active</c>: DescribeTable's Table once its status is ACTIVE, every
    /// <paramref name="intervalSeconds"/>; fails with <c>table stayed {status!r} for {budget_s}s</c>.
    /// </summary>
    public static async Task<TableDescription> AwaitTableActive(this IAmazonDynamoDB ddb, string table, double budgetSeconds = 240, double intervalSeconds = 3)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            if (desc.TableStatus?.Value == "ACTIVE")
            {
                return desc;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table stayed {Py.Repr(desc.TableStatus)} for {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }
}
