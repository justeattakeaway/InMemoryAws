// Translated from behavioral/dynamodb/check_list_backups_exclusive_start_arn_under_37_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-backups-exclusive-start-arn-under-37-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListBackupsExclusiveStartArnUnder37CharsRejected
{
    private const string Check = "list-backups-exclusive-start-arn-under-37-chars-rejected";

    /// <summary>
    /// ListBackups resumes after a real backup ARN given as ExclusiveStartBackupArn, but refuses a
    /// 36-character value, one under the 37-character minimum, before reading any backup.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-backups-exclusive-start-arn-under-37-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lbarn-");

        await ddb.CreateKeyedTable(table, "ticket", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var backupArn = (await ddb.CreateBackupRetrying(table, $"{table}-snap", attempts: 8,
            pause: attempt => Math.Min(2 * Math.Pow(2, attempt), 30))).BackupArn;
        ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, backupArn));

        // The new backup is listed once it is AVAILABLE; poll for that terminal state.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(240);
        var pause = 1.0;
        while (true)
        {
            var status = await ddb.BackupStatus(backupArn);
            if (status == "AVAILABLE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"backup stayed {Py.Repr(status)} past the deadline");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 15.0);
        }

        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        pause = 1.0;
        List<string> listed;
        while (true)
        {
            listed = await BackupArns(ddb, table);
            if (listed.Contains(backupArn))
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"ListBackups never listed the table's backup; saw {listed.Count}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 15.0);
        }

        Ensure(listed.SequenceEqual([backupArn]), $"the table has one backup, ListBackups listed {listed.Count}");

        var after = await ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, ExclusiveStartBackupArn = backupArn });
        Ensure(after.BackupSummaries is { Count: 0 },
            $"resuming after the only backup returned {after.BackupSummaries?.Count ?? 0} more");
        Ensure(after.LastEvaluatedBackupArn is null, "resuming after the only backup returned a token");

        var shortArn = new string('s', 36);
        // The SDK would stop a 36-character value before sending it; the service's refusal is graded.
        var raw = ctx.Dynamo;
        var got = (await DynamoDbItemChecks.Refusal(
            () => raw.ListBackupsAsync(new ListBackupsRequest { TableName = table, ExclusiveStartBackupArn = shortArn }),
            answer => $"the request was expected to be refused but returned {answer}")).CodeAndMessage();
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{shortArn}' at 'exclusiveStartBackupArn' failed to "
            + "satisfy constraint: Member must have length greater than or equal to 37");
        Ensure(got == want, $"a 36-character start ARN: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        Ensure((await BackupArns(ddb, table)).SequenceEqual([backupArn]), "the refused listing changed the backups listed");
    }

    /// <summary>Every backup ARN ListBackups reports for <paramref name="table"/>, following LastEvaluatedBackupArn.</summary>
    private static async Task<List<string>> BackupArns(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string table)
    {
        List<string> arns = [];
        var request = new ListBackupsRequest { TableName = table };
        for (var i = 0; i < 20; i++)
        {
            var page = await ddb.ListBackupsAsync(request);
            arns.AddRange((page.BackupSummaries ?? []).Select(b => b.BackupArn));
            if (string.IsNullOrEmpty(page.LastEvaluatedBackupArn))
            {
                return arns;
            }

            request.ExclusiveStartBackupArn = page.LastEvaluatedBackupArn;
        }

        throw Fail($"ListBackups kept paging past 20 pages for one table: {Py.Repr(arns)}");
    }
}
