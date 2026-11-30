// Translated from behavioral/dynamodb/check_update_add_number_set_onto_stored_number_set_unions_by_numeric_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-add-number-set-onto-stored-number-set-unions-by-numeric-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateAddNumberSetOntoStoredNumberSetUnionsByNumericValue
{
    private const string Check = "update-add-number-set-onto-stored-number-set-unions-by-numeric-value";

    /// <summary>
    /// ADD of a Number Set onto a stored Number Set yields the union compared by numeric value,
    /// so 2.0 merges with a stored 2 and 1E1 with a stored 10; sibling attributes stay as they were.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-add-number-set-onto-stored-number-set-unions-by-numeric-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nsadd-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 45.0),
            status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("id", S("scores")));
        await ddb.PutItemAsync(table, Item(("id", S("scores")), ("levels", NS("2", "10", "-3.5")), ("label", S("untouched"))));

        var returned = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD levels :more",
            ExpressionAttributeValues = Item((":more", NS("2.0", "1E1", "7", "0.25"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        var returnedNames = Sorted(returned.Keys);
        Ensure(
            Py.Equal(returnedNames, new[] { "levels" }),
            $"UPDATED_NEW after ADD on one attribute should return only that attribute, got {Py.Repr(returnedNames)}");
        decimal[] want = [-3.5m, 0.25m, 2m, 7m, 10m];
        var wantRepr = Py.Repr(want);
        Ensure(
            Numbers(returned["levels"]).SequenceEqual(want),
            $"UPDATED_NEW levels {Py.Repr(returned["levels"])} is not the numeric union {wantRepr}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Numbers(stored["levels"]).SequenceEqual(want),
            $"stored levels {Py.Repr(stored["levels"])} is not the numeric union {wantRepr}");
        Ensure(
            stored["levels"].NS.Count == 5,
            $"2.0 and 1E1 equal stored members, so the set must hold 5 numbers, got {Py.Repr(stored["levels"])}");
        Ensure(Py.Equal(stored["label"], S("untouched")), $"sibling attribute changed: {Py.Repr(stored["label"])}");

        // The union is a set: the attribute's type stays NS and size() counts its distinct members.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = :seen",
            ConditionExpression = "attribute_type(levels, :ns) AND size(levels) = :five",
            ExpressionAttributeValues = Item((":seen", S("five-members")), (":ns", S("NS")), (":five", N("5"))),
        });
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after["label"], S("five-members")),
            $"the condition on the unioned set's type and size did not hold; label is {Py.Repr(after["label"])}");
    }

    private static List<decimal> Numbers(AttributeValue attr) =>
        [.. attr.NS.Select(v => decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).Order()];
}
