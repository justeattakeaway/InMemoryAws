// Translated from behavioral/dynamodb/check_transact_write_items_action_cap_outranks_a_missing_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-action-cap-outranks-a-missing-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsActionCapOutranksAMissingTable
{
    private const string Check = "transact-write-items-action-cap-outranks-a-missing-table";
    private const int Cap = 100;
    private const string OverCapMessage =
        "1 validation error detected: Value at 'TransactItems' failed to satisfy constraint: " +
        "Member must have length less than or equal to 100";

    /// <summary>
    /// A TransactWriteItems naming a table that does not exist is refused ResourceNotFoundException,
    /// but with 101 actions the 100-action cap ValidationException wins; neither writes, and the
    /// same request at 100 actions on existing tables commits every item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-action-cap-outranks-a-missing-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-txcap-");
        var absent = FidelityContext.UniqueName("sim2real-behav-txnone-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var stray = new TransactWriteItem { Put = new Put { TableName = absent, Item = Item(("pk", S("stray-000"))) } };

        // One break: exactly at the cap, one action names a table that was never created.
        List<TransactWriteItem> atCap = [.. Puts(table, "solo", Cap - 1), stray];
        var got = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = atCap }),
            answer => $"the transaction was expected to be refused but committed: {answer}")).CodeAndMessage();
        Ensure(
            got == ("ResourceNotFoundException", "Requested resource not found"),
            $"a 100-action transaction naming a missing table must be refused as not found, got {Py.Repr(got)}");
        var stored = await Keys(ddb, table);
        Ensure(stored.Count == 0, $"a refused transaction must write nothing, the table holds {Py.Repr(Sorted(stored).Take(5).ToList())}");

        // Two breaks: the same missing table, and one action over the cap.
        List<TransactWriteItem> overCap = [.. Puts(table, "pair", Cap), stray];
        got = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = overCap }),
            answer => $"the transaction was expected to be refused but committed: {answer}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", OverCapMessage),
            $"a 101-action transaction naming a missing table must fail the action cap first, got {Py.Repr(got)}");
        stored = await Keys(ddb, table);
        Ensure(stored.Count == 0, $"a refused transaction must write nothing, the table holds {Py.Repr(Sorted(stored).Take(5).ToList())}");

        // Both repaired: 100 actions, every one on the existing table.
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Puts(table, "pair", Cap) });
        stored = await Keys(ddb, table);
        var want = Enumerable.Range(0, Cap).Select(n => $"pair-{n:D3}").ToHashSet(StringComparer.Ordinal);
        Ensure(
            stored.SetEquals(want),
            "the repaired 100-action transaction must write exactly its 100 items; " +
            $"{stored.Count} stored, missing {Py.Repr(Sorted(want.Except(stored)).Take(5).ToList())}, " +
            $"extra {Py.Repr(Sorted(stored.Except(want)).Take(5).ToList())}");
    }

    private static List<TransactWriteItem> Puts(string table, string prefix, int count) =>
        [.. Enumerable.Range(0, count).Select(n => new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S($"{prefix}-{n:D3}"))) } })];

    private static async Task<HashSet<string>> Keys(IAmazonDynamoDB ddb, string table) =>
        (await SeededTable.ScanAll(ddb, table)).Items.Select(i => i["pk"].S).ToHashSet(StringComparer.Ordinal);
}
