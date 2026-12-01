// Translated from behavioral/dynamodb/check_update_item_condition_in_matches_list_operand_by_ordered_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-in-matches-list-operand-by-ordered-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionInMatchesListOperandByOrderedValue
{
    private const string Check = "update-item-condition-in-matches-list-operand-by-ordered-value";

    private const string Unmet = "The conditional request failed";

    /// <summary>
    /// An UpdateItem condition 'attr IN (...)' accepts List operands and matches a stored List only by
    /// equal elements in equal order; a reordered or shorter List fails the condition.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-in-matches-list-operand-by-ordered-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-inlst-");
        var waitS = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: Math.Max(1, (int)(waitS / 2))));
        await ddb.UntilActive(
            table,
            waitS,
            status => $"table status {Py.Repr(status)} after {waitS.ToString("F0", CultureInfo.InvariantCulture)}s, expected ACTIVE");

        var key = Item(("pk", S("route")));
        var stops = L(S("north"), N("2"));
        var original = Item(("pk", S("route")), ("stops", stops), ("hits", N("0")));
        await ddb.PutItemAsync(table, original);

        async Task<UpdateItemResponse> Bump(Dictionary<string, AttributeValue> values)
        {
            var all = Item((":one", N("1")));
            foreach (var (name, value) in values)
            {
                all[name] = value;
            }

            return await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET hits = hits + :one",
                ConditionExpression = "stops IN (" + string.Join(", ", Sorted(values.Keys)) + ")",
                ExpressionAttributeValues = all,
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
        }

        var reordered = L(N("2"), S("north"));
        var shorter = L(S("north"));
        var retyped = L(S("north"), S("2"));
        var got = (await Refusal(
            () => Bump(Item((":a", reordered), (":b", shorter), (":c", retyped))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ConditionalCheckFailedException", Unmet)),
            $"'stops IN' with only reordered, shorter and re-typed Lists answered {Py.Repr(got)}, expected " +
            $"('ConditionalCheckFailedException', {Py.Repr(Unmet)})");
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, original), $"item after the unmet IN condition is {Py.Repr(item)}, expected {Py.Repr(original)}");

        var resp = await Bump(Item((":a", reordered), (":b", L(S("north"), N("2")))));
        Ensure(
            Py.Equal(resp.Attributes, Item(("hits", N("1")))),
            $"'stops IN' with an equal List among the operands returned {Py.Repr(resp.Attributes)}, " +
            "expected hits=1");

        // A single equal List operand also matches, and a Number written as '2.0' equals '2'.
        resp = await Bump(Item((":only", L(S("north"), N("2.0")))));
        Ensure(
            Py.Equal(resp.Attributes, Item(("hits", N("2")))),
            $"'stops IN (:only)' with an equal List returned {Py.Repr(resp.Attributes)}, expected hits=2");

        var final = (await ddb.ConsistentItem(table, key))!;
        var expected = Item(("pk", S("route")), ("stops", stops), ("hits", N("2")));
        Ensure(
            Py.Equal(final, expected),
            $"item after two matching IN conditions is {Py.Repr(final)}, expected hits=2 and stops unchanged");
    }
}
