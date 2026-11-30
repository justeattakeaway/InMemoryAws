// Translated from behavioral/dynamodb/check_update_if_not_exists_number_set_keeps_existing_and_seeds_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-if-not-exists-number-set-keeps-existing-and-seeds-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateIfNotExistsNumberSetKeepsExistingAndSeedsAbsent
{
    private const string Check = "update-if-not-exists-number-set-keeps-existing-and-seeds-absent";

    /// <summary>
    /// SET x = if_not_exists(x, :ns) keeps a stored number set, seeds an absent one (on an
    /// existing item and on a new one) as a true set later ADDs merge into, and an empty set default
    /// is refused.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-if-not-exists-number-set-keeps-existing-and-seeds-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-inens-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table still {Py.Repr(status)} at the deadline");

        var held = Item(("pk", S("held")));
        await ddb.PutItemAsync(table, Item(("pk", S("held")), ("sizes", NS("3", "5"))));
        var fallback = Item((":fallback", NS("10", "20")));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = held,
            UpdateExpression = "SET sizes = if_not_exists(sizes, :fallback), " +
                "spare = if_not_exists(spare, :fallback)",
            ExpressionAttributeValues = fallback,
        });
        var item = (await ddb.ConsistentItem(table, held))!;
        Ensure(
            Numbers(item["sizes"]).SetEquals([3, 5]),
            $"if_not_exists replaced the stored set: sizes is {Py.Repr(item["sizes"])}, expected {{3, 5}}");
        Ensure(
            Numbers(item["spare"]).SetEquals([10, 20]),
            $"if_not_exists on an absent attribute stored {Py.Repr(item.GetValueOrDefault("spare"))}, expected NS {{10, 20}}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = held,
            UpdateExpression = "ADD spare :extra",
            ExpressionAttributeValues = Item((":extra", NS("20", "30"))),
        });
        var merged = (await ddb.ConsistentItem(table, held))!["spare"];
        Ensure(
            Numbers(merged).SetEquals([10, 20, 30]),
            $"ADD into the seeded set gave {Py.Repr(merged)}, expected the union {{10, 20, 30}}");

        var fresh = Item(("pk", S("fresh")));
        var created = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = fresh,
            UpdateExpression = "SET sizes = if_not_exists(sizes, :fallback)",
            ExpressionAttributeValues = fallback,
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(Sorted(created.Keys), new[] { "pk", "sizes" }) && Numbers(created["sizes"]).SetEquals([10, 20]),
            $"if_not_exists on a new item returned {Py.Repr(created)}, expected pk plus NS {{10, 20}}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = held,
                UpdateExpression = "SET other = if_not_exists(other, :none)",
                ExpressionAttributeValues = Item((":none", NS())),
            }),
            answer => $"the update was expected to be refused, yet it returned {answer}")).CodeAndMessage();
        const string wanted =
            "1 validation error detected: One or more parameter values were invalid: " +
            "An number set  may not be empty";
        Ensure(
            Py.Equal((code, message), ("ValidationException", wanted)),
            $"an empty number-set default answered {Py.Repr(code)}: {Py.Repr(message)}; expected {Py.Repr(wanted)}");
        var after = (await ddb.ConsistentItem(table, held))!;
        Ensure(
            Py.Equal(Sorted(after.Keys), new[] { "pk", "sizes", "spare" }),
            $"the refused update left attributes {Py.Repr(Sorted(after.Keys))}, expected pk, sizes and spare");
    }

    /// <summary>The members of a number-set attribute as ints; fails on any other type.</summary>
    private static HashSet<int> Numbers(AttributeValue attr)
    {
        Ensure(Py.Equal(Sorted(Py.Boto(attr).Keys), new[] { "NS" }), $"expected a number set, got {Py.Repr(attr)}");
        return [.. attr.NS.Select(n => int.Parse(n, CultureInfo.InvariantCulture))];
    }
}
