// Translated from behavioral/dynamodb/check_update_item_begins_with_on_stored_list_map_set_and_bool_is_false.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-stored-list-map-set-and-bool-is-false</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnStoredListMapSetAndBoolIsFalse
{
    private const string Check = "update-item-begins-with-on-stored-list-map-set-and-bool-is-false";

    /// <summary>
    /// begins_with with a String prefix is parsed for any path but holds only on a String: on a
    /// stored List, Map, String Set or Boolean it is false and the write is refused unapplied.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-stored-list-map-set-and-bool-is-false")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwtypes-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("invoice-77")));

        // Every non-string value holds "inv" where a string reading of it could find a prefix.
        var stored = Item(
            ("doc", S("invoice-77")),
            ("title", S("inv-2024-draft")),
            ("lines", L(S("inv-line-a"), S("inv-line-b"))),
            ("meta", M(("inv", S("inv-ref")))),
            ("labels", SS("inv-open", "inv-paid")),
            ("flag", Bool(true)),
            ("hits", N("0")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> CountIfPrefixed(string attr, string prefix) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "begins_with(#a, :p)",
            ExpressionAttributeNames = Names(("#a", attr)),
            ExpressionAttributeValues = Item((":one", N("1")), (":p", S(prefix))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        foreach (var (attr, prefix) in new[] { ("lines", "inv"), ("meta", "inv"), ("labels", "inv"), ("flag", "t") })
        {
            var got = await RefusedWith(() => CountIfPrefixed(attr, prefix), answer => $"the call should have been refused but was applied: {answer}");
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"begins_with({attr}, {Py.Repr(prefix)}) on a stored {Py.Boto(stored[attr]).Keys.First()} answered " +
                $"{Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(WithSortedSets(unchanged), WithSortedSets(stored)), $"the refused writes changed the item to {Py.Repr(unchanged)}");

        // The legal neighbour: the same prefix on the String attribute holds and the write applies.
        var applied = await CountIfPrefixed("title", "inv");
        Ensure(
            Py.Equal(applied.Attributes, Item(("hits", N("1")))),
            $"begins_with(title, 'inv') on a String returned {Py.Repr(applied.Attributes)}");
        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored) { ["hits"] = N("1") };
        Ensure(
            Py.Equal(WithSortedSets(final), WithSortedSets(want)),
            $"after the one applied write the item reads {Py.Repr(final)}, expected hits 1 and nothing else changed");
    }
}
