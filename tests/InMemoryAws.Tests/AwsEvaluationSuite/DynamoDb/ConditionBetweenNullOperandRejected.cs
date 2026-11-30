// Translated from behavioral/dynamodb/check_condition_between_null_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.condition-between-null-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ConditionBetweenNullOperandRejected
{
    private const string Check = "condition-between-null-operand-rejected";
    private const string NullOperand =
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand " +
        "type for operator or function; operator or function: BETWEEN, operand type: NULL";

    /// <summary>
    /// A NULL bound in a BETWEEN condition is refused even beside a Number bound, while an attribute
    /// stored as NULL only fails the condition, and passes it once it holds a Number in range.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.condition-between-null-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-btw-null-");
        await ddb.CreateKeyedTable(table, "room", Check);

        // Waiter attempts at 2 s that fit the remaining budget, with a floor of 15.
        int Polls() => Math.Max(15, (int)(((ctx.TimeLeftSeconds is var left and > 0 ? left : 300.0) - 30.0) / 2));

        ctx.OnCleanup(async () => await DropTable(ddb, table, waitMaxAttempts: Polls())());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Polls());

        var key = Item(("room", S("lab-3")));
        await ddb.PutItemAsync(table, Item(("room", S("lab-3")), ("celsius", N("21")), ("humidity", Null())));

        Task<UpdateItemResponse> Mark(string condition, AttributeValue low) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET checked = list_append(checked, :tick)",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":tick", L(S(condition))), (":lo", low), (":hi", N("60"))),
        });

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET checked = :none",
            ExpressionAttributeValues = Item((":none", L())),
        });

        // Legal neighbour: Number bounds around a Number attribute.
        await Mark("celsius BETWEEN :lo AND :hi", N("10"));

        var got = (await Refusal(() => Mark("celsius BETWEEN :lo AND :hi", Null()), answer => $"the conditional update was not refused: {answer}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", NullOperand),
            $"a NULL lower bound answered {Py.Repr(got)}, expected {Py.Repr(("ValidationException", NullOperand))}");

        got = (await Refusal(() => Mark("humidity BETWEEN :lo AND :hi", N("10")), answer => $"the conditional update was not refused: {answer}")).CodeAndMessage();
        Ensure(got == ConditionFailed, $"BETWEEN on a stored NULL attribute answered {Py.Repr(got)}, expected the condition to be false");

        var item = (await ddb.ConsistentItem(table, key))!;
        var want = L(S("celsius BETWEEN :lo AND :hi"));
        Ensure(
            Py.Equal(item.GetValueOrDefault("checked"), want) && Py.Equal(item.GetValueOrDefault("humidity"), Null()),
            $"after the refusals read checked={Py.Repr(item.GetValueOrDefault("checked"))} humidity={Py.Repr(item.GetValueOrDefault("humidity"))}," +
            $" expected checked={Py.Repr(want)} and humidity still NULL");

        // Restore: a Number in range makes the identical conditional update apply.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET humidity = :h",
            ExpressionAttributeValues = Item((":h", N("45"))),
        });
        await Mark("humidity BETWEEN :lo AND :hi", N("10"));
        item = (await ddb.ConsistentItem(table, key))!;
        want = L(S("celsius BETWEEN :lo AND :hi"), S("humidity BETWEEN :lo AND :hi"));
        Ensure(
            Py.Equal(item.GetValueOrDefault("checked"), want),
            $"after humidity became 45, checked is {Py.Repr(item.GetValueOrDefault("checked"))}, expected {Py.Repr(want)}");
    }
}
