// Translated from behavioral/dynamodb/check_update_item_set_plus_minus_on_map_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-plus-minus-on-map-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetPlusMinusOnMapRejected
{
    private const string Check = "update-item-set-plus-minus-on-map-rejected";

    private const string MapValueMinus =
        "1 validation error detected: Invalid UpdateExpression: " +
        "Incorrect operand type for operator or function; " +
        "operator or function: -, operand type: M";

    /// <summary>
    /// SET arithmetic refuses a Map operand, whether the stored attribute or the supplied value
    /// is the Map, and writes nothing; the same + and - on Number operands apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-plus-minus-on-map-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-mapmath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 10)) / 2)))());
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60)),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("meter-1")));
        var original = Item(
            ("id", S("meter-1")),
            ("limits", M(("soft", N("2")), ("hard", N("8")))),
            ("used", N("4")));
        await ddb.PutItemAsync(table, original);

        // The stored attribute is a Map and the value a Number: refused when the item is read.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET limits = limits + :step",
                ExpressionAttributeValues = Item((":step", N("1"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"SET limits = limits + 1 with limits a Map answered {Py.Repr((code, message))}, " +
            $"expected ('ValidationException', {Py.Repr(IncorrectOperandType)})");

        // The supplied value is a Map and the stored attribute a Number.
        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET used = used - :chunk",
                ExpressionAttributeValues = Item((":chunk", M(("n", N("1"))))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", MapValueMinus)),
            $"SET used = used - <Map value> answered {Py.Repr((code, message))}, " +
            $"expected ('ValidationException', {Py.Repr(MapValueMinus)})");

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(untouched, original),
            $"after both refused updates the item is {Py.Repr(untouched)}, expected {Py.Repr(original)}");

        // Legal neighbours: the same + and - forms on Number operands, one a leaf inside the Map.
        var applied = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET used = used - :step, limits.hard = limits.hard + :step",
            ExpressionAttributeValues = Item((":step", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(applied, Item(("used", N("3")), ("limits", M(("hard", N("9")))))),
            $"SET used = used - 1, limits.hard = limits.hard + 1 returned {Py.Repr(applied)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        var expected = Item(
            ("id", S("meter-1")),
            ("limits", M(("soft", N("2")), ("hard", N("9")))),
            ("used", N("3")));
        Ensure(Py.Equal(final, expected), $"the stored item after the accepted update is {Py.Repr(final)}");
    }
}
