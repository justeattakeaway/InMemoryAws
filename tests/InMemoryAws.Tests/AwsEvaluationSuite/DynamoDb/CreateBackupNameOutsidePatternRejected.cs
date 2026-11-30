// Translated from behavioral/dynamodb/check_create_backup_name_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-backup-name-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBackupNameOutsidePatternRejected
{
    private const string Check = "create-backup-name-outside-pattern-rejected";

    /// <summary>
    /// CreateBackup accepts a name of letters, digits, underscore, hyphen and dot, and refuses one
    /// holding a colon, which leaves no backup in the table's listing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-backup-name-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bkname-");

        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 100));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var good = "orders_weekly-v1.0";
        var made = await ddb.CreateBackupRetrying(table, good, attempts: 10, pause: attempt => Math.Min(2 * Math.Pow(2, attempt), 20));
        var arn = made.BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, arn));
        Ensure(made.BackupName == good, $"CreateBackup echoed name {Py.Repr(made.BackupName)}");

        var described = (await ddb.DescribeBackupAsync(new DescribeBackupRequest { BackupArn = arn })).BackupDescription;
        Ensure(described.BackupDetails.BackupName == good,
            $"DescribeBackup names the backup {Py.Repr(described.BackupDetails.BackupName)}");
        Ensure(described.SourceTableDetails.TableName == table, "DescribeBackup names a different source table");

        var bad = "orders:weekly";
        var got = (await DynamoDbItemChecks.Refusal(
            () => ddb.CreateBackupAsync(new CreateBackupRequest { TableName = table, BackupName = bad }),
            answer => $"CreateBackup was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        Ensure(got == (
            "ValidationException",
            $"1 validation error detected: Value '{bad}' at 'backupName' failed to satisfy "
            + "constraint: Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+"),
            $"a backup name with a colon gave {Py.Repr(got)}");

        List<string> listed = [];
        var delay = 1.0;
        for (var i = 0; i < 10; i++)
        {
            listed = [.. (await ddb.ListTableBackups(table)).Select(b => b.BackupName)];
            if (listed.Count > 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 10.0);
        }

        Ensure(listed.SequenceEqual([good]),
            $"ListBackups for the table returned {Py.Repr(listed)}; only {Py.Repr(good)} should exist, "
            + "the refused name must leave no backup");
    }
}
