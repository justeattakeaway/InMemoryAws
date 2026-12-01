// Translated from behavioral/dynamodb/check_update_item_add_refuses_stored_boolean_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-refuses-stored-boolean-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddRefusesStoredBooleanAttribute
{
    private const string Check = "update-item-add-refuses-stored-boolean-attribute";

    private const string BoolOperandMessage =
        "1 validation error detected: Invalid UpdateExpression: " +
        "Incorrect operand type for operator or function; " +
        "operator: ADD, operand type: BOOL, typeSet: ALLOWED_FOR_ADD_OPERAND";

    /// <summary>
    /// ADD of a number onto a stored BOOL attribute is refused and leaves the item unchanged,
    /// as is a BOOL ADD operand, while ADD of the same number onto a stored number increments it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-refuses-stored-boolean-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-booladd-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("switch")));
        await ddb.PutItemAsync(table, Item(("pk", S("switch")), ("armed", Bool(false)), ("tally", N("4"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        // Legal neighbour: the same ADD operand onto a stored number.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD tally :three",
            ExpressionAttributeValues = Item((":three", N("3"))),
        });
        Ensure(Py.Equal((await Stored()).GetValueOrDefault("tally"), N("7")), "ADD 3 onto 4 did not store 7");

        async Task<(string? Code, string? Message)> Refused(string expression, Dictionary<string, AttributeValue> values) =>
            (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = values,
                }),
                answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();

        var got = await Refused("ADD armed :three", Item((":three", N("3"))));
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"ADD onto a stored BOOL: expected {Py.Repr(("ValidationException", IncorrectOperandType))}, " +
            $"got {Py.Repr(got)}");
        got = await Refused("ADD tally :flag", Item((":flag", Bool(true))));
        Ensure(
            Py.Equal(got, ("ValidationException", BoolOperandMessage)),
            $"ADD with a BOOL operand: expected {Py.Repr(("ValidationException", BoolOperandMessage))}, " +
            $"got {Py.Repr(got)}");

        var final = await Stored();
        Ensure(
            Py.Equal(final.GetValueOrDefault("armed"), Bool(false)),
            $"the refused ADD changed armed to {Py.Repr(final.GetValueOrDefault("armed"))}");
        Ensure(
            Py.Equal(final.GetValueOrDefault("tally"), N("7")),
            $"a refused ADD changed tally to {Py.Repr(final.GetValueOrDefault("tally"))}; expected the control's 7");
    }
}
