// Translated from behavioral/dynamodb/check_transact_write_items_action_cap_outranks_an_oversized_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-action-cap-outranks-an-oversized-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsActionCapOutranksAnOversizedItemRejected
{
    private const string Check = "transact-write-items-action-cap-outranks-an-oversized-item-rejected";
    private const int ActionCap = 100;
    private const int ItemSizeLimit = 400 * 1024;
    private const int LegalBody = 300 * 1024;
    private const string CapMessage =
        "1 validation error detected: Value at 'TransactItems' failed to satisfy constraint: " +
        "Member must have length less than or equal to 100";
    private const string OversizeMessage = "Item size has exceeded the maximum allowed size";

    /// <summary>
    /// A TransactWriteItems Put over the 400 KB item limit is refused, but at 101 actions the
    /// 100-action cap ValidationException is the one reported; neither writes, and 100 actions whose
    /// large item fits the limit commit every item.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ServiceQuotas.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-action-cap-outranks-an-oversized-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-txsize-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        // One break: 100 actions, one of them a Put whose item is past the item size limit.
        List<TransactWriteItem> withinCap = [.. SmallPuts(table, ActionCap - 1), BulkyPut(table, ItemSizeLimit)];
        var got = await Refused(ddb, withinCap);
        Ensure(
            got == ("ValidationException", OversizeMessage),
            "a 100-action transaction holding an oversized item: expected " +
            $"{Py.Repr(("ValidationException", OversizeMessage))}, got {Py.Repr(got)}");
        var held = await StoredIds(ddb, table);
        Ensure(held.Count == 0, $"the refused transaction wrote {held.Count} items, e.g. {Py.Repr(Sorted(held).Take(3).ToList())}");

        // Two breaks: the same oversized item, and one action past the cap.
        List<TransactWriteItem> overCap = [.. SmallPuts(table, ActionCap), BulkyPut(table, ItemSizeLimit)];
        Ensure(overCap.Count == ActionCap + 1, $"built {overCap.Count} actions, wanted {ActionCap + 1}");
        got = await Refused(ddb, overCap);
        Ensure(
            got == ("ValidationException", CapMessage),
            "101 actions holding an oversized item: expected the cap refusal " +
            $"{Py.Repr(("ValidationException", CapMessage))}, got {Py.Repr(got)}");
        held = await StoredIds(ddb, table);
        Ensure(held.Count == 0, $"the refused transaction wrote {held.Count} items, e.g. {Py.Repr(Sorted(held).Take(3).ToList())}");

        // Both repaired: 100 actions, the large item within the limit.
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = [.. SmallPuts(table, ActionCap - 1), BulkyPut(table, LegalBody)],
        });
        held = await StoredIds(ddb, table);
        HashSet<string> expected = [.. Enumerable.Range(0, ActionCap - 1).Select(i => $"row#{i:D3}"), "bulky"];
        Ensure(
            held.SetEquals(expected),
            $"the repaired transaction should hold exactly {ActionCap} items; {held.Count} held, " +
            $"missing {Py.Repr(Sorted(expected.Except(held)).Take(3).ToList())}, unexpected {Py.Repr(Sorted(held.Except(expected)).Take(3).ToList())}");
        var bulky = (await ddb.ConsistentItem(table, Item(("pk", S("bulky")))))!;
        var bodyLen = bulky["body"].S.Length;
        Ensure(bodyLen == LegalBody, $"the large item's body reads back {bodyLen} characters, wrote {LegalBody}");
    }

    private static async Task<(string? Code, string? Message)> Refused(IAmazonDynamoDB ddb, List<TransactWriteItem> actions) =>
        (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = actions }),
            outcome => $"the transaction should have been refused, but it committed: {outcome}")).CodeAndMessage();

    /// <summary>The partition keys held in <paramref name="table"/>, from a strongly consistent scan of every page.</summary>
    private static async Task<HashSet<string>> StoredIds(IAmazonDynamoDB ddb, string table) =>
        [.. (await SeededTable.ScanAll(ddb, table, request => request.ProjectionExpression = "pk")).Items.Select(row => row["pk"].S)];

    /// <summary><paramref name="count"/> Put actions of small items on distinct keys.</summary>
    private static IEnumerable<TransactWriteItem> SmallPuts(string table, int count) =>
        Enumerable.Range(0, count).Select(i => new TransactWriteItem
        {
            Put = new Put { TableName = table, Item = Item(("pk", S($"row#{i:D3}"))) },
        });

    /// <summary>A Put of one item whose <c>body</c> string holds <paramref name="bodyLen"/> characters.</summary>
    private static TransactWriteItem BulkyPut(string table, int bodyLen) =>
        new() { Put = new Put { TableName = table, Item = Item(("pk", S("bulky")), ("body", S(new string('z', bodyLen)))) } };
}
