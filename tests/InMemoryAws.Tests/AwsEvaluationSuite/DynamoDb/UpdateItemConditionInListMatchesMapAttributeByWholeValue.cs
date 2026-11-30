// Translated from behavioral/dynamodb/check_update_item_condition_in_list_matches_map_attribute_by_whole_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-in-list-matches-map-attribute-by-whole-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionInListMatchesMapAttributeByWholeValue
{
    private const string Check = "update-item-condition-in-list-matches-map-attribute-by-whole-value";

    /// <summary>
    /// `path IN (...)` on a Map attribute compares whole maps: a member with the same entries in
    /// another key order admits UpdateItem, while one differing in a value or an extra key does not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-in-list-matches-map-attribute-by-whole-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-inmap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        var budget = Math.Max(20.0, ctx.TimeLeftSeconds - 40.0);
        await ddb.UntilActive(
            table,
            budget,
            state => $"table still {Py.Repr(state)} after {budget.ToString("F0", CultureInfo.InvariantCulture)}s");

        var key = Item(("id", S("parcel")));
        var box = Item(("width", N("4")), ("depth", N("9")), ("label", S("fragile")));
        await ddb.PutItemAsync(table, Item(("id", S("parcel")), ("size", new AttributeValue { M = box }), ("rev", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Fetch() => (await ddb.ConsistentItem(table, key))!;

        Task<UpdateItemResponse> Mark(string rev, params Dictionary<string, AttributeValue>[] maps)
        {
            var refs = maps.Select((_, n) => $":m{n}").ToList();
            var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
            for (var n = 0; n < maps.Length; n++)
            {
                values[refs[n]] = new AttributeValue { M = maps[n] };
            }

            values[":r"] = N(rev);
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET rev = :r",
                ConditionExpression = $"#sz IN ({string.Join(", ", refs)})",
                ExpressionAttributeNames = Names(("#sz", "size")),
                ExpressionAttributeValues = values,
            });
        }

        var otherValue = Item(("width", N("4")), ("depth", N("8")), ("label", S("fragile")));
        var extraKey = Item(("width", N("4")), ("depth", N("9")), ("label", S("fragile")), ("lid", Bool(true)));
        var reordered = Item(("label", S("fragile")), ("depth", N("9")), ("width", N("4")));

        await Mark("1", otherValue, reordered);
        var first = await Fetch();
        Ensure(
            Py.Equal(first["rev"], N("1")),
            $"IN with an equal map in another key order left rev at {Py.Repr(first.GetValueOrDefault("rev"))}");
        Ensure(
            Py.Equal(first["size"], new AttributeValue { M = box }),
            $"the compared map changed to {Py.Repr(first.GetValueOrDefault("size"))}");

        // Neighbour: one map differs in a single value, the other carries one key more.
        var got = (await Refusal(
            () => Mark("2", otherValue, extraKey),
            answer => $"IN condition was satisfied when no list member should equal the map: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"IN over unequal maps answered {Py.Repr(got)}");
        var second = await Fetch();
        Ensure(Py.Equal(second["rev"], N("1")), $"a refused IN still moved rev to {Py.Repr(second.GetValueOrDefault("rev"))}");

        // A map holding a subset of the entries is not equal either.
        var subset = Item(("width", N("4")), ("depth", N("9")));
        got = (await Refusal(
            () => Mark("3", subset),
            answer => $"IN condition was satisfied when no list member should equal the map: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"IN over a map with one entry fewer answered {Py.Repr(got)}");
        var third = await Fetch();
        Ensure(Py.Equal(third["rev"], N("1")), $"the subset map still moved rev to {Py.Repr(third.GetValueOrDefault("rev"))}");
    }
}
