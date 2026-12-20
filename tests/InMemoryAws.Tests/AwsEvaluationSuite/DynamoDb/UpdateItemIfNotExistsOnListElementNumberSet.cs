// Translated from behavioral/dynamodb/check_update_item_if_not_exists_on_list_element_number_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-on-list-element-number-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsOnListElementNumberSet
{
    private const string Check = "update-item-if-not-exists-on-list-element-number-set";

    /// <summary>
    /// if_not_exists on a list element keeps a stored Number Set there and, past the list's end,
    /// appends the default as a real set ADD merges into; with no list at all the path is refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-on-list-element-number-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-inelns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, 120));
        await ddb.UntilActive(table, Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0)), _ => "table not ACTIVE by its deadline");

        var shelf = Item(("pk", S("shelf")));
        await ddb.PutItemAsync(table, Item(("pk", S("shelf")), ("bins", L(NS("4", "6")))));
        var seed = Item((":seed", NS("11", "12")));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = shelf,
            UpdateExpression = "SET bins[0] = if_not_exists(bins[0], :seed), " +
                               "bins[5] = if_not_exists(bins[5], :seed)",
            ExpressionAttributeValues = seed,
        });
        var bins = (await ddb.ConsistentItem(table, shelf))!["bins"].L;
        Ensure(bins.Count == 2, $"expected the stored element plus one appended, got {Py.Repr(bins)}");
        Ensure(Py.Equal(NumberSet(bins[0]), new[] { 4, 6 }), $"if_not_exists replaced the stored set: {Py.Repr(bins[0])}");
        Ensure(Py.Equal(NumberSet(bins[1]), new[] { 11, 12 }), $"the past-the-end default landed as {Py.Repr(bins[1])}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = shelf,
            UpdateExpression = "ADD bins[1] :more",
            ExpressionAttributeValues = Item((":more", NS("12", "13"))),
        });
        var merged = (await ddb.ConsistentItem(table, shelf))!["bins"].L;
        Ensure(
            Py.Equal(NumberSet(merged[1]), new[] { 11, 12, 13 }) && Py.Equal(NumberSet(merged[0]), new[] { 4, 6 }),
            $"ADD into the appended set left the list as {Py.Repr(merged)}");

        var bare = Item(("pk", S("bare")));
        await ddb.PutItemAsync(table, Item(("pk", S("bare")), ("label", S("empty"))));
        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = bare,
                UpdateExpression = "SET bins[0] = if_not_exists(bins[0], :seed)",
                ExpressionAttributeValues = seed,
            }),
            answer => $"the update was expected to be refused, but returned {answer}");
        Ensure(
            Py.Equal(got, ("ValidationException", "The document path provided in the update expression is invalid for update")),
            $"if_not_exists on an element of a missing list answered {Py.Repr(got)}");
        var left = await ddb.ConsistentItem(table, bare);
        Ensure(Py.Equal(left, Item(("pk", S("bare")), ("label", S("empty")))), $"the refused update changed the item: {Py.Repr(left)}");
    }

    /// <summary>The check's <c>_number_set</c>: a Number Set's members as sorted integers.</summary>
    private static List<int> NumberSet(AttributeValue attr)
    {
        Ensure(Py.Boto(attr).Keys.SequenceEqual(["NS"]), $"expected a Number Set, got {Py.Repr(attr)}");
        return [.. attr.NS.Select(n => int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).Order()];
    }
}
