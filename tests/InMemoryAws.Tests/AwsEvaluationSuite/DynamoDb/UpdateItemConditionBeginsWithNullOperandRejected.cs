// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_null_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-null-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithNullOperandRejected
{
    private const string Check = "update-item-condition-begins-with-null-operand-rejected";

    /// <summary>
    /// begins_with refuses a NULL substring operand and writes nothing, while a String operand
    /// applies, and a String operand against a stored NULL attribute only evaluates false.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-null-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwnull-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("row")));
        await ddb.PutItemAsync(
            table,
            Item(("pk", S("row")), ("label", S("alpha-one")), ("gone", Null()), ("stage", S("start"))));

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        Task<UpdateItemResponse> Update(string stage, string path, AttributeValue operand) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :st",
            ConditionExpression = "begins_with(#a, :p)",
            ExpressionAttributeNames = Names(("#st", "stage"), ("#a", path)),
            ExpressionAttributeValues = Item((":st", S(stage)), (":p", operand)),
        });

        // A String prefix that matches the stored String applies the write.
        await Update("string-operand", "label", S("alpha"));
        var control = await Read();
        Ensure(
            Py.Equal(control["stage"], S("string-operand")),
            $"a matching String prefix left stage {Py.Repr(control["stage"])}, expected 'string-operand'");

        // The same function with a NULL operand is a type error in the expression itself.
        var got = (await Refusal(
            () => Update("null-operand", "label", Null()),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
                "operator or function; operator or function: begins_with, operand type: NULL")),
            $"begins_with with a NULL operand answered {Py.Repr(got)}");
        var afterRefusal = await Read();
        Ensure(
            Py.Equal(afterRefusal, control),
            $"the refused update changed the item from {Py.Repr(control)} to {Py.Repr(afterRefusal)}");

        // A String operand against an attribute that stores NULL is legal and evaluates false.
        got = (await Refusal(
            () => Update("null-stored", "gone", S("alpha")),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"begins_with of a String prefix on a stored NULL answered {Py.Repr(got)}");
        var final = await Read();
        Ensure(
            Py.Equal(final, control) && Py.Equal(final["gone"], Null()),
            $"a false begins_with condition changed the item from {Py.Repr(control)} to {Py.Repr(final)}");
    }
}
