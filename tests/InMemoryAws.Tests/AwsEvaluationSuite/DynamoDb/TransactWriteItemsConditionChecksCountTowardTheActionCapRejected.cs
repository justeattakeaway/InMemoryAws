// Translated from behavioral/dynamodb/check_transact_write_items_condition_checks_count_toward_the_action_cap_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-condition-checks-count-toward-the-action-cap-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsConditionChecksCountTowardTheActionCapRejected
{
    private const string Check = "transact-write-items-condition-checks-count-toward-the-action-cap-rejected";
    private const int Cap = 100;
    private const int Guards = 2;

    /// <summary>
    /// ConditionChecks count toward TransactWriteItems' 100-action cap across tables: 98 Puts and 2
    /// checks commit, while 99 Puts and the same 2 passing checks are refused and write nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-condition-checks-count-toward-the-action-cap-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var orders = await NewTable(ctx, ddb, "sim2real-behav-txord-");
        var guards = await NewTable(ctx, ddb, "sim2real-behav-txgrd-");
        foreach (var name in new[] { orders, guards })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        }

        for (var g = 0; g < Guards; g++)
        {
            await ddb.PutItemAsync(guards, Item(("pk", S($"guard-{g}"))));
        }

        var atCap = Transaction(orders, guards, "first", Cap - Guards);
        Ensure(atCap.Count == Cap, $"the control transaction must carry {Cap} actions, built {atCap.Count}");
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = atCap });
        var committed = Enumerable.Range(0, Cap - Guards).Select(n => $"first-{n:D3}").ToHashSet(StringComparer.Ordinal);
        var stored = await Keys(ddb, orders);
        Ensure(
            stored.SetEquals(committed),
            $"the 100-action transaction must write its 98 Puts; {stored.Count} stored, " +
            $"missing {Py.Repr(Sorted(committed.Except(stored)).Take(5).ToList())}, extra {Py.Repr(Sorted(stored.Except(committed)).Take(5).ToList())}");

        var overCap = Transaction(orders, guards, "second", Cap - Guards + 1);
        Ensure(overCap.Count == Cap + 1, $"the refused transaction must carry 101 actions, built {overCap.Count}");
        var got = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = overCap }),
            answer => $"the transaction was expected to be refused but committed: {answer}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value at 'TransactItems' failed to satisfy constraint: " +
                "Member must have length less than or equal to 100"),
            $"99 Puts plus 2 ConditionChecks must exceed the action cap, got {Py.Repr(got)}");
        stored = await Keys(ddb, orders);
        Ensure(
            stored.SetEquals(committed),
            "a refused transaction must write none of its Puts; " +
            $"{Py.Repr(Sorted(stored.Except(committed)).Take(5).ToList())} appeared beside the committed items");
        var guardKeys = await Keys(ddb, guards);
        Ensure(
            guardKeys.SetEquals(Enumerable.Range(0, Guards).Select(g => $"guard-{g}")),
            $"ConditionCheck targets must be left as written, the guard table holds {Py.Repr(Sorted(guardKeys))}");
    }

    private static async Task<string> NewTable(FidelityContext ctx, IAmazonDynamoDB ddb, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        return name;
    }

    /// <summary><paramref name="writes"/> Puts into <paramref name="orders"/> plus one ConditionCheck per guard item in <paramref name="guards"/>.</summary>
    private static List<TransactWriteItem> Transaction(string orders, string guards, string batch, int writes) =>
    [
        .. Enumerable.Range(0, writes).Select(n => new TransactWriteItem { Put = new Put { TableName = orders, Item = Item(("pk", S($"{batch}-{n:D3}"))) } }),
        .. Enumerable.Range(0, Guards).Select(g => new TransactWriteItem
        {
            ConditionCheck = new ConditionCheck { TableName = guards, Key = Item(("pk", S($"guard-{g}"))), ConditionExpression = "attribute_exists(pk)" },
        }),
    ];

    private static async Task<HashSet<string>> Keys(IAmazonDynamoDB ddb, string table) =>
        (await SeededTable.ScanAll(ddb, table)).Items.Select(i => i["pk"].S).ToHashSet(StringComparer.Ordinal);
}
