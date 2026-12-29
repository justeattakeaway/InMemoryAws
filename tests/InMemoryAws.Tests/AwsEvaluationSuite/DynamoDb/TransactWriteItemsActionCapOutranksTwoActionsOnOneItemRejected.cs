// Translated from behavioral/dynamodb/check_transact_write_items_action_cap_outranks_two_actions_on_one_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-action-cap-outranks-two-actions-on-one-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsActionCapOutranksTwoActionsOnOneItemRejected
{
    private const string Check = "transact-write-items-action-cap-outranks-two-actions-on-one-item-rejected";
    private const int ActionCap = 100;
    private const string CapMessage =
        "1 validation error detected: Value at 'TransactItems' failed to satisfy constraint: " +
        "Member must have length less than or equal to 100";
    private const string SameItemMessage = "Transaction request cannot include multiple operations on one item";

    /// <summary>
    /// Two actions on one item refuse a TransactWriteItems, but at 101 actions the 100-action cap
    /// ValidationException is the one reported; neither request writes anything, and the same request
    /// with 100 actions on distinct items commits all of them.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-action-cap-outranks-two-actions-on-one-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-txprec-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        // One break: 100 actions, but a ConditionCheck and a Put name the same item.
        List<TransactWriteItem> withinCap = [.. Writes(table, "dup", ActionCap - 1), GuardOn(table, "dup#000")];
        Ensure(withinCap.Count == ActionCap, $"built {withinCap.Count} actions, wanted {ActionCap}");
        var got = await Refused(ddb, withinCap);
        Ensure(
            got == ("ValidationException", SameItemMessage),
            "a 100-action transaction with two actions on one item: expected " +
            $"{Py.Repr(("ValidationException", SameItemMessage))}, got {Py.Repr(got)}");
        var held = await StoredIds(ddb, table);
        Ensure(held.Count == 0, $"the refused transaction wrote {held.Count} items, e.g. {Py.Repr(Sorted(held).Take(3).ToList())}");

        // Two breaks: the same shared item, and one action past the cap.
        List<TransactWriteItem> overCap = [.. Writes(table, "dup", ActionCap), GuardOn(table, "dup#000")];
        Ensure(overCap.Count == ActionCap + 1, $"built {overCap.Count} actions, wanted {ActionCap + 1}");
        got = await Refused(ddb, overCap);
        Ensure(
            got == ("ValidationException", CapMessage),
            "101 actions with two on one item: expected the cap refusal " +
            $"{Py.Repr(("ValidationException", CapMessage))}, got {Py.Repr(got)}");
        held = await StoredIds(ddb, table);
        Ensure(held.Count == 0, $"the refused transaction wrote {held.Count} items, e.g. {Py.Repr(Sorted(held).Take(3).ToList())}");

        // Both repaired: 100 actions, each on its own item.
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [.. Writes(table, "dup", ActionCap)] });
        held = await StoredIds(ddb, table);
        var expected = Enumerable.Range(0, ActionCap).Select(i => $"dup#{i:D3}").ToHashSet();
        Ensure(
            held.SetEquals(expected),
            $"the repaired transaction should hold exactly {ActionCap} items; {held.Count} held, " +
            $"missing {Py.Repr(Sorted(expected.Except(held)).Take(3).ToList())}, unexpected {Py.Repr(Sorted(held.Except(expected)).Take(3).ToList())}");
    }

    private static async Task<(string? Code, string? Message)> Refused(IAmazonDynamoDB ddb, List<TransactWriteItem> actions) =>
        (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = actions }),
            outcome => $"the transaction should have been refused, but it committed: {outcome}")).CodeAndMessage();

    /// <summary>The partition keys held in <paramref name="table"/>, from a strongly consistent scan of every page.</summary>
    private static async Task<HashSet<string>> StoredIds(IAmazonDynamoDB ddb, string table) =>
        [.. (await SeededTable.ScanAll(ddb, table, request => request.ProjectionExpression = "pk")).Items.Select(row => row["pk"].S)];

    /// <summary><paramref name="count"/> Put actions on distinct items labelled <paramref name="label"/>.</summary>
    private static IEnumerable<TransactWriteItem> Writes(string table, string label, int count) =>
        Enumerable.Range(0, count).Select(i => new TransactWriteItem
        {
            Put = new Put
            {
                TableName = table,
                Item = Item(("pk", S($"{label}#{i:D3}")), ("n", N(i.ToString(CultureInfo.InvariantCulture)))),
            },
        });

    /// <summary>A ConditionCheck on <paramref name="itemId"/>, the same item a Put in the request writes.</summary>
    private static TransactWriteItem GuardOn(string table, string itemId) => new()
    {
        ConditionCheck = new ConditionCheck
        {
            TableName = table,
            Key = Item(("pk", S(itemId))),
            ConditionExpression = "attribute_not_exists(pk)",
        },
    };
}
