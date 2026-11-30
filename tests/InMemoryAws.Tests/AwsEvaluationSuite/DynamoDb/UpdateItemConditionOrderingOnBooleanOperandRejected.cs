// Translated from behavioral/dynamodb/check_update_item_condition_ordering_on_boolean_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-ordering-on-boolean-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionOrderingOnBooleanOperandRejected
{
    private const string Check = "update-item-condition-ordering-on-boolean-operand-rejected";

    private static readonly string[] OrderingOperators = ["<", "<=", ">", ">="];

    private static string BoolOperandMessage(string op) =>
        "1 validation error detected: Invalid ConditionExpression: " +
        "Incorrect operand type for operator or function; " +
        $"operator or function: {op}, operand type: BOOL";

    /// <summary>
    /// UpdateItem refuses &lt;, &lt;=, &gt; and &gt;= on a BOOL operand in its condition, naming the operator,
    /// and writes nothing; = and &lt;&gt; on the same BOOL attribute are evaluated and gate the write.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-ordering-on-boolean-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-boolcmp-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("flagged")));
        await ddb.PutItemAsync(table, Item(("pk", S("flagged")), ("enabled", Bool(true)), ("step", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        // Legal neighbours: equality and inequality are the comparisons a BOOL admits.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET step = :one",
            ConditionExpression = "enabled = :yes",
            ExpressionAttributeValues = Item((":one", N("1")), (":yes", Bool(true))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET step = :two",
            ConditionExpression = "enabled <> :no",
            ExpressionAttributeValues = Item((":two", N("2")), (":no", Bool(false))),
        });
        var afterControls = await Stored();
        Ensure(
            Py.Equal(afterControls.GetValueOrDefault("step"), N("2")),
            "= and <> on a true BOOL should both have allowed their writes; step is " +
            $"{Py.Repr(afterControls.GetValueOrDefault("step"))}");

        // A false equality on the BOOL is evaluated, not ignored: it blocks its write.
        var blocked = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET step = :three",
                ConditionExpression = "enabled = :no",
                ExpressionAttributeValues = Item((":three", N("3")), (":no", Bool(false))),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(blocked, ConditionFailed),
            $"enabled = false on a true BOOL: expected {Py.Repr(ConditionFailed)}, got {Py.Repr(blocked)}");
        var afterBlocked = await Stored();
        Ensure(
            Py.Equal(afterBlocked.GetValueOrDefault("step"), N("2")),
            $"a failed = condition on a BOOL wrote step={Py.Repr(afterBlocked.GetValueOrDefault("step"))}; expected 2");

        foreach (var op in OrderingOperators)
        {
            var got = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "SET step = :nine",
                    ConditionExpression = $"enabled {op} :yes",
                    ExpressionAttributeValues = Item((":nine", N("9")), (":yes", Bool(true))),
                }),
                answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
            var want = ("ValidationException", BoolOperandMessage(op));
            Ensure(Py.Equal(got, want), $"enabled {op} :yes: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        }

        var final = await Stored();
        Ensure(
            Py.Equal(final.GetValueOrDefault("step"), N("2")),
            $"a refused ordering comparison wrote step={Py.Repr(final.GetValueOrDefault("step"))}; expected 2");
        Ensure(
            Py.Equal(final.GetValueOrDefault("enabled"), Bool(true)),
            $"enabled changed: {Py.Repr(final.GetValueOrDefault("enabled"))}");
    }
}
