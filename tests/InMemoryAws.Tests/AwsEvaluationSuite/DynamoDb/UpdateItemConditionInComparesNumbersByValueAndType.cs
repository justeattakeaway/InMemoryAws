// Translated from behavioral/dynamodb/check_update_item_condition_in_compares_numbers_by_value_and_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-in-compares-numbers-by-value-and-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionInComparesNumbersByValueAndType
{
    private const string Check = "update-item-condition-in-compares-numbers-by-value-and-type";

    /// <summary>
    /// An UpdateItem condition `n IN (...)` over a stored Number matches an operand equal in
    /// value however it is written, and never a String spelling of it or a different number.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-in-compares-numbers-by-value-and-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-in-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("reading")));
        await ddb.PutItemAsync(table, Item(("id", S("reading")), ("qty", N("7.5")), ("marks", L())));

        async Task<Dictionary<string, AttributeValue>> Mark(string label, string condition, Dictionary<string, AttributeValue> values)
        {
            var all = Item((":m", L(S(label))));
            foreach (var (name, value) in values)
            {
                all[name] = value;
            }

            return (await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET marks = list_append(marks, :m)",
                ConditionExpression = condition,
                ExpressionAttributeValues = all,
                ReturnValues = ReturnValue.UPDATED_NEW,
            })).Attributes;
        }

        async Task<List<string>> Marks()
        {
            var item = await ddb.ConsistentItem(table, key);
            return item?.GetValueOrDefault("marks")?.L?.Select(e => e.S).ToList() ?? [];
        }

        var output = await Mark("value", "qty IN (:a, :b, :c)", Item((":a", N("1")), (":b", N("7.50")), (":c", N("40"))));
        Ensure(
            Py.Equal(output, Item(("marks", L(S("value"))))),
            $"qty IN (1, 7.50, 40) over a stored 7.5 should apply; UPDATED_NEW {Py.Repr(output)}");

        var refused = new (string Label, string Condition, Dictionary<string, AttributeValue> Values)[]
        {
            ("string spelling", "qty IN (:s)", Item((":s", S("7.5")))),
            ("near numbers", "qty IN (:x, :y, :z)", Item((":x", N("75")), (":y", N("0.75")), (":z", N("7.51")))),
        };
        foreach (var (label, condition, values) in refused)
        {
            var got = (await Refusal(
                () => Mark(label, condition, values),
                answer => $"the conditional update was expected to fail but applied: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"{condition} with the {label} operands over a stored Number 7.5 gave {Py.Repr(got)}, " +
                $"expected {Py.Repr(ConditionFailed)}");
            var marks = await Marks();
            Ensure(
                Py.Equal(marks, new[] { "value" }),
                $"after the failed {label} IN the list is {Py.Repr(marks)}, expected ['value'] unchanged");
        }

        output = await Mark("negated", "NOT (qty IN (:x, :y))", Item((":x", N("75")), (":y", N("0.75"))));
        Ensure(
            Py.Equal(output, Item(("marks", L(S("value"), S("negated"))))),
            $"NOT (qty IN (75, 0.75)) over a stored 7.5 should apply; UPDATED_NEW {Py.Repr(output)}");

        var final = await ddb.ConsistentItem(table, key) ?? [];
        Ensure(
            Py.Equal(final.GetValueOrDefault("qty"), N("7.5")),
            $"the compared Number must be untouched; qty is {Py.Repr(final.GetValueOrDefault("qty"))}");
        Ensure(
            Py.Equal(final.GetValueOrDefault("marks")?.L?.Select(e => e.S).ToList() ?? [], new[] { "value", "negated" }),
            $"final marks are {Py.Repr(final.GetValueOrDefault("marks"))}, expected value then negated");
    }
}
