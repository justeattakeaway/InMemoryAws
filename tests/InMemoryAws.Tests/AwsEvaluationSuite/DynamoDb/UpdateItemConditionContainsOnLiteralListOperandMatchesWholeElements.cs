// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_literal_list_operand_matches_whole_elements.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-literal-list-operand-matches-whole-elements</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnLiteralListOperandMatchesWholeElements
{
    private const string Check = "update-item-condition-contains-on-literal-list-operand-matches-whole-elements";

    /// <summary>
    /// contains() accepts a List value as its first operand and holds only for a whole element of
    /// the same type: a String, a Number and a Map element match; a prefix or the number as a String
    /// do not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-literal-list-operand-matches-whole-elements")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-litlist-");
        await ddb.CreateKeyedTable(table, "route", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("route", S("north-loop")));
        await ddb.PutItemAsync(table, Item(("route", S("north-loop")), ("hits", L())));
        var stops = L(S("harbour"), N("42"), M(("gate", S("b"))));

        Task<UpdateItemResponse> Note(AttributeValue needle, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = list_append(hits, :mark)",
            ConditionExpression = "contains(:stops, :needle)",
            ExpressionAttributeValues = Item((":stops", stops), (":needle", needle), (":mark", L(S(label)))),
        });

        async Task<List<string>> Hits() => [.. (await ddb.ConsistentItem(table, key))!["hits"].L.Select(entry => entry.S)];

        foreach (var (label, needle) in new[] { ("string", S("harbour")), ("number", N("42")), ("map", M(("gate", S("b")))) })
        {
            await Note(needle, label);
        }

        var matched = await Hits();
        Ensure(
            Py.Equal(matched, new[] { "string", "number", "map" }),
            $"contains on the List value matched {Py.Repr(matched)}, expected string, number and map in order");

        foreach (var (label, needle) in new[] { ("a prefix of an element", S("harb")), ("the number as a String", S("42")) })
        {
            var got = await RefusedWith(() => Note(needle, label), answer => $"the conditional write was accepted: {answer}");
            Ensure(Py.Equal(got, ConditionFailed), $"contains on the List value with {label} answered {Py.Repr(got)}");
        }

        var unchanged = await Hits();
        Ensure(
            Py.Equal(unchanged, new[] { "string", "number", "map" }),
            $"the failed contains conditions still changed hits to {Py.Repr(unchanged)}");
    }
}
