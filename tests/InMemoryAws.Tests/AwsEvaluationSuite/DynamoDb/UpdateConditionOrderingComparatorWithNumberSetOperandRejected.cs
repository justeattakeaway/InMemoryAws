// Translated from behavioral/dynamodb/check_update_condition_ordering_comparator_with_number_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-ordering-comparator-with-number-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionOrderingComparatorWithNumberSetOperandRejected
{
    private const string Check = "update-condition-ordering-comparator-with-number-set-operand-rejected";

    /// <summary>
    /// &lt;, &lt;=, &gt; and &gt;= refuse a Number Set operand before the item is read, while = accepts it;
    /// a stored Number Set ordered against a Number is no error but a condition that is false.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-ordering-comparator-with-number-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nsord-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table stuck in {Py.Repr(status)} instead of ACTIVE");

        var key = Item(("id", S("sizes")));
        await ddb.PutItemAsync(table, Item(("id", S("sizes")), ("sizes", NS("3", "7")), ("rev", N("0"))));

        UpdateItemRequest SetRev(Dictionary<string, AttributeValue> target, string condition, string next, AttributeValue bound) => new()
        {
            TableName = table,
            Key = target,
            UpdateExpression = "SET rev = :next",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":next", N(next)), (":bound", bound)),
        };

        static string Expected(string op) =>
            "1 validation error detected: Invalid ConditionExpression: Incorrect operand type " +
            $"for operator or function; operator or function: {op}, operand type: NS";

        foreach (var op in new[] { "<", "<=", ">", ">=" })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(SetRev(key, $"sizes {op} :bound", "1", NS("9"))),
                answer => $"the conditional update was expected to fail but succeeded: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", Expected(op))),
                $"sizes {op} :bound with an NS bound answered {Py.Repr(code)} {Py.Repr(message)}");
        }

        // With no item under the key a read-first evaluation would fail the condition instead.
        var vacant = Item(("id", S("vacant")));
        foreach (var op in new[] { "<", "<=", ">", ">=" })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(SetRev(vacant, $"sizes {op} :bound", "1", NS("9"))),
                answer => $"the conditional update was expected to fail but succeeded: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", Expected(op))),
                $"sizes {op} :bound on a key with no item answered {Py.Repr(code)} {Py.Repr(message)}");
        }

        var absent = await ddb.ConsistentItem(table, vacant);
        Ensure(absent is null, $"a refused update created an item: {Py.Repr(absent)}");

        // A stored set ordered against a scalar Number parses, and evaluates false.
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(SetRev(key, "sizes < :bound", "2", N("100"))),
            answer => $"the conditional update was expected to fail but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"sizes < 100 against a stored NS answered {Py.Repr(got.Code)} {Py.Repr(got.Message)}");
        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(held["rev"], N("0")), $"a refused conditional update changed rev to {Py.Repr(held["rev"])}");

        // Legal neighbour: equality takes an NS operand and compares sets without order.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET rev = :next",
            ConditionExpression = "sizes = :same",
            ExpressionAttributeValues = Item((":next", N("3")), (":same", NS("7", "3"))),
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["rev"], N("3")), $"sizes = {{7, 3}} held but rev is {Py.Repr(final["rev"])}");
        Ensure(Py.Equal(Sorted(final["sizes"].NS), new[] { "3", "7" }), $"sizes changed to {Py.Repr(final["sizes"])}");
    }
}
