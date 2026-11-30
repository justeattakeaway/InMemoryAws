// Translated from behavioral/dynamodb/check_update_item_between_with_boolean_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-between-with-boolean-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBetweenWithBooleanBoundsRejected
{
    private const string Check = "update-item-between-with-boolean-bounds-rejected";

    private const string BoolOperand =
        "1 validation error detected: Invalid ConditionExpression: " +
        "Incorrect operand type for operator or function; " +
        "operator or function: BETWEEN, operand type: BOOL";

    /// <summary>
    /// A BETWEEN whose bounds are Booleans is refused as a ValidationException before any write,
    /// while BETWEEN over Number bounds and Boolean equality on the same item both apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-between-with-boolean-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-btwbool-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(
            ddb,
            table,
            waitMaxAttempts: Math.Max(5, (int)(Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 10)) / 2)))());
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60)),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("switch-1")));
        var original = Item(("id", S("switch-1")), ("enabled", Bool(true)), ("level", N("5")));
        await ddb.PutItemAsync(table, original);

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET marked = :mark",
                ConditionExpression = "enabled BETWEEN :lo AND :hi",
                ExpressionAttributeValues = Item((":lo", Bool(false)), (":hi", Bool(true)), (":mark", S("bool-range"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", BoolOperand)),
            $"enabled BETWEEN false AND true answered {Py.Repr((code, message))}, " +
            $"expected ('ValidationException', {Py.Repr(BoolOperand)})");

        var untouched = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(untouched, original),
            $"after the refused BETWEEN the item is {Py.Repr(untouched)}, expected {Py.Repr(original)}");

        // Legal neighbour: the same BETWEEN form over Number bounds on the Number attribute.
        var ranged = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET marked = :mark",
            ConditionExpression = "#lvl BETWEEN :lo AND :hi",
            ExpressionAttributeNames = Names(("#lvl", "level")),
            ExpressionAttributeValues = Item((":lo", N("1")), (":hi", N("9")), (":mark", S("number-range"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(ranged, Item(("marked", S("number-range")))),
            $"level BETWEEN 1 AND 9 with level 5 returned {Py.Repr(ranged)}");

        // A Boolean is compared with = against a Boolean value.
        var flagged = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET marked = :mark",
            ConditionExpression = "enabled = :on",
            ExpressionAttributeValues = Item((":on", Bool(true)), (":mark", S("bool-equal"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(flagged, Item(("marked", S("bool-equal")))),
            $"enabled = true with enabled true returned {Py.Repr(flagged)}");

        var final = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(original, StringComparer.Ordinal) { ["marked"] = S("bool-equal") };
        Ensure(Py.Equal(final, expected), $"the stored item after both accepted updates is {Py.Repr(final)}");
    }
}
