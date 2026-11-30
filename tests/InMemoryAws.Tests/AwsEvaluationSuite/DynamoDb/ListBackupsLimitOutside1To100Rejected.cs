// Translated from behavioral/dynamodb/check_list_backups_limit_outside_1_to_100_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-backups-limit-outside-1-to-100-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListBackupsLimitOutside1To100Rejected
{
    private const string Check = "list-backups-limit-outside-1-to-100-rejected";

    // From fields: the SDK's analyzers refuse literal values outside the modelled range.
    private static readonly int ZeroLimit = 0;
    private static readonly int OverLimit = 101;

    /// <summary>
    /// ListBackups refuses a Limit of 0 or 101 with a ValidationException naming the bound; Limit 1
    /// pages one backup at a time and Limit 100 returns both of the table's backups at once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-backups-limit-outside-1-to-100-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bklimit-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var arns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var label in new[] { "first", "second" })
        {
            var arn = (await ddb.CreateBackupRetrying(table, $"sim2real-{label}", attempts: 10,
                pause: attempt => Math.Min(Math.Pow(2, attempt), 20))).BackupArn;
            ctx.OnCleanup(DynamoDbTableChecks.DropBackup(ddb, arn));
            arns.Add(arn);
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(150);
        foreach (var arn in DynamoDbItemChecks.Sorted(arns))
        {
            var status = await ddb.BackupStatus(arn);
            while (status != "AVAILABLE")
            {
                Ensure(FidelityTime.UtcNow < deadline, $"a backup stayed {Py.Repr(status)}");
                await FidelityTime.Delay(TimeSpan.FromSeconds(3));
                status = await ddb.BackupStatus(arn);
            }
        }

        var got = await Refusal(() => ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = OverLimit }));
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '101' at 'limit' failed to satisfy constraint: "
            + "Member must have value less than or equal to 100"),
            $"Limit 101 answered {Py.Repr(got)}");
        got = await Refusal(() => unchecked_.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = ZeroLimit }));
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '0' at 'limit' failed to satisfy constraint: "
            + "Member must have value greater than or equal to 1"),
            $"Limit 0 answered {Py.Repr(got)}");

        // Positive controls at the bounds themselves.
        var whole = await ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = 100 });
        var seen = (whole.BackupSummaries ?? []).Select(s => s.BackupArn).ToHashSet(StringComparer.Ordinal);
        while (!seen.SetEquals(arns))
        {
            Ensure(FidelityTime.UtcNow < deadline, $"Limit 100 listed {seen.Count} of the 2 backups");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
            whole = await ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = 100 });
            seen = (whole.BackupSummaries ?? []).Select(s => s.BackupArn).ToHashSet(StringComparer.Ordinal);
        }

        var first = await ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = 1 });
        var pageOne = (first.BackupSummaries ?? []).Select(s => s.BackupArn).ToList();
        Ensure(pageOne.Count == 1, $"Limit 1 returned {pageOne.Count} summaries");
        Ensure(first.LastEvaluatedBackupArn == pageOne[0], "Limit 1 did not report its one backup as LastEvaluatedBackupArn");
        var second = await ddb.ListBackupsAsync(new ListBackupsRequest { TableName = table, Limit = 1, ExclusiveStartBackupArn = pageOne[0] });
        var pageTwo = (second.BackupSummaries ?? []).Select(s => s.BackupArn).ToList();
        Ensure(pageTwo.Count == 1, $"the second Limit 1 page returned {pageTwo.Count} summaries");
        Ensure(pageOne.Concat(pageTwo).ToHashSet(StringComparer.Ordinal).SetEquals(arns), "the two Limit 1 pages did not cover both backups");
    }

    private static async Task<(string? Code, string? Message)> Refusal(Func<Task<ListBackupsResponse>> call) =>
        (await DynamoDbItemChecks.Refusal(call, answer => $"the call was accepted but should have been refused: {answer}")).CodeAndMessage();
}
