// Translated from behavioral/dynamodb/check_create_backup_table_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-backup-table-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBackupTableNameLengthBoundsRejected
{
    private const string Check = "create-backup-table-name-length-bounds-rejected";

    // From a field: the SDK's analyzers refuse an empty literal table name.
    private static readonly string EmptyName = string.Empty;

    /// <summary>
    /// CreateBackup refuses a 1025-character TableName at the 1024 bound and an empty one under the
    /// table-name rule, while the table's own name is backed up; the refusals add no backup.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-backup-table-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bkname-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var tooLong = new string('b', 1025);
        var got = await Refusal(() => ddb.CreateBackupAsync(new CreateBackupRequest { TableName = tooLong, BackupName = "sim2real-over" }));
        Ensure(got == (
            "ValidationException",
            $"1 validation error detected: Value '{tooLong}' at 'tableName' failed to satisfy "
            + "constraint: Member must have length less than or equal to 1024"),
            $"a 1025-character TableName answered {Py.Repr(got)}");

        got = await Refusal(() => unchecked_.CreateBackupAsync(new CreateBackupRequest { TableName = EmptyName, BackupName = "sim2real-empty" }));
        Ensure(got == (
            "ValidationException",
            "2 validation errors detected: Value '' at 'tableName' failed to satisfy constraint: "
            + "Member must have length greater than or equal to 3; Value '' at 'tableName' failed to "
            + "satisfy constraint: Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+"),
            $"an empty TableName answered {Py.Repr(got)}");

        // Positive control: the same request naming the table that exists.
        var backupName = "sim2real-control";
        var made = await ddb.CreateBackupRetrying(table, backupName, attempts: 10, pause: attempt => Math.Min(Math.Pow(2, attempt), 20));
        var arn = made.BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, arn));
        Ensure(made.BackupName == backupName, $"the backup was named {Py.Repr(made.BackupName)}");

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        var listed = await OwnBackups(ddb, table);
        while (!listed.ContainsKey(backupName))
        {
            Ensure(FidelityTime.UtcNow < deadline, $"ListBackups never showed the control backup: {Py.Repr(listed)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            listed = await OwnBackups(ddb, table);
        }

        Ensure(listed.Count == 1 && listed[backupName] == arn,
            $"expected only the control backup on the table, ListBackups reported {Py.Repr(DynamoDbItemChecks.Sorted(listed.Keys))}");
        var described = (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription.BackupDetails;
        while (described.BackupStatus?.Value != "AVAILABLE")
        {
            Ensure(FidelityTime.UtcNow < deadline, $"the control backup stayed {Py.Repr(described.BackupStatus)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            described = (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription.BackupDetails;
        }

        Ensure(described.BackupName == backupName, $"DescribeBackup named {Py.Repr(described.BackupName)}");
    }

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task<CreateBackupResponse>> call) =>
        (await DynamoDbItemChecks.Refusal(call, answer => $"the call was accepted but should have been refused: {answer}")).CodeAndMessage();

    /// <summary>Backup name -> ARN for every backup ListBackups reports for <paramref name="table"/>.</summary>
    private static async Task<Dictionary<string, string>> OwnBackups(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string table)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var summary in await ddb.ListTableBackups(table))
        {
            found[summary.BackupName] = summary.BackupArn;
        }

        return found;
    }
}
