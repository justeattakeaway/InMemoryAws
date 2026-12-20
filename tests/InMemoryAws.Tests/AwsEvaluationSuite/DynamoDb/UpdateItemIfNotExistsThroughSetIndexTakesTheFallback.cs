// Translated from behavioral/dynamodb/check_update_item_if_not_exists_through_set_index_takes_the_fallback.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-through-set-index-takes-the-fallback</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsThroughSetIndexTakesTheFallback
{
    private const string Check = "update-item-if-not-exists-through-set-index-takes-the-fallback";

    /// <summary>
    /// if_not_exists treats a path through a string set's index or a number's member as absent and
    /// stores the fallback, yet keeps a real list element and a whole stored set.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-through-set-index-takes-the-fallback")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-inefb-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("crate-3")));
        var stored = Item(
            ("id", S("crate-3")),
            ("colours", SS("amber", "teal")),
            ("weight", N("42")),
            ("stops", L(S("depot"), S("dock"))));
        await ddb.PutItemAsync(table, stored);

        var resp = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression =
                "SET fromSet = if_not_exists(colours[0], :fb), " +
                "fromNumber = if_not_exists(weight.grams, :fb), " +
                "fromList = if_not_exists(stops[1], :fb), " +
                "wholeSet = if_not_exists(colours, :fb)",
            ExpressionAttributeValues = Item((":fb", S("unset"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        var expectedNew = Item(
            ("fromSet", S("unset")),
            ("fromNumber", S("unset")),
            ("fromList", S("dock")),
            ("wholeSet", SS("amber", "teal")));
        Ensure(Py.Equal(WithSortedSets(resp), expectedNew), $"UPDATED_NEW returned {Py.Repr(resp)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(Sorted(item["colours"].SS), new[] { "amber", "teal" }), $"the source string set changed to {Py.Repr(item["colours"])}");
        Ensure(Py.Equal(Sorted(item["wholeSet"].SS), new[] { "amber", "teal" }), $"if_not_exists over the whole set stored {Py.Repr(item["wholeSet"])}");
        var rest = item.Where(kv => kv.Key is not ("colours" or "wholeSet")).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(rest, Item(
                ("id", S("crate-3")),
                ("weight", N("42")),
                ("stops", stored["stops"]),
                ("fromSet", S("unset")),
                ("fromNumber", S("unset")),
                ("fromList", S("dock")))),
            $"a consistent read returned {Py.Repr(item)}");
    }
}
