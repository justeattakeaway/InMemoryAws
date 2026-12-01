// Translated from behavioral/dynamodb/check_list_backups_lowercase_backup_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-backups-lowercase-backup-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListBackupsLowercaseBackupTypeRejected
{
    private const string Check = "list-backups-lowercase-backup-type-rejected";

    /// <summary>
    /// ListBackups finds a table's on-demand backup under BackupType USER and ALL, not SYSTEM,
    /// and refuses the lowercase spelling 'user' with ValidationException instead of folding case.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-backups-lowercase-backup-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bktype-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, 180, status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var arn = (await ddb.CreateBackupRetrying(table, $"{table}-bk", attempts: 8,
            pause: attempt => Math.Min(Math.Pow(2, attempt), 20))).BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, arn));

        string? status = null;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        while (FidelityTime.UtcNow < deadline)
        {
            status = await ddb.BackupStatus(arn);
            if (status == "AVAILABLE")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(status == "AVAILABLE", $"backup never became AVAILABLE; last status {Py.Repr(status)}");

        var user = new HashSet<string>(StringComparer.Ordinal);
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        while (FidelityTime.UtcNow < deadline)
        {
            user = await Listed(ddb, table, "USER");
            if (user.Contains(arn))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(user.SetEquals([arn]),
            $"BackupType USER listed {user.Count} backup(s); own backup present: {(user.Contains(arn) ? "True" : "False")}");
        var everything = await Listed(ddb, table, "ALL");
        Ensure(everything.Contains(arn), $"BackupType ALL omitted the on-demand backup; {everything.Count} listed");
        var system = await Listed(ddb, table, "SYSTEM");
        Ensure(!system.Contains(arn), "BackupType SYSTEM listed the on-demand backup");

        // Sent as JSON: the .NET SDK would send "user" as its constant USER.
        var got = await ctx.RawRefusal("ListBackups", new Dictionary<string, string> { ["TableName"] = table, ["BackupType"] = "user" },
            answer => $"the request was expected to be refused but was accepted: {answer}");
        (string?, string?) expected = (
            "ValidationException",
            "1 validation error detected: Value 'user' at 'backupType' failed to satisfy constraint: "
            + "Member must satisfy enum value set: [ALL, AWS_BACKUP, USER, SYSTEM]");
        Ensure(got == expected, $"BackupType 'user': expected {Py.Repr(expected)}, got {Py.Repr(got)}");
    }

    /// <summary>Every backup ARN ListBackups returns for <paramref name="table"/> under <paramref name="backupType"/>, all pages.</summary>
    private static async Task<HashSet<string>> Listed(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string table, string backupType) =>
        (await ddb.ListTableBackups(table, backupType)).Select(b => b.BackupArn).ToHashSet(StringComparer.Ordinal);
}
