// Translated from behavioral/dynamodb/check_update_item_begins_with_bool_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-bool-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithBoolOperandRejected
{
    private const string Check = "update-item-begins-with-bool-operand-rejected";

    private const string OperandTypeMsg =
        "1 validation error detected: " +
        "Invalid ConditionExpression: Incorrect operand type for operator or function; " +
        "operator or function: begins_with, operand type: BOOL";

    /// <summary>
    /// UpdateItem refuses a begins_with whose prefix operand is a Boolean as a malformed condition,
    /// while a String prefix is evaluated: false against a stored Boolean, true against a String.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-bool-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwbool-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("sku", S("widget-9")));
        var stored = Item(("sku", S("widget-9")), ("label", S("true-blue")), ("active", Bool(true)));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> TagIfPrefixed(string attr, AttributeValue prefix) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET tagged = :t",
            ConditionExpression = "begins_with(#a, :p)",
            ExpressionAttributeNames = Names(("#a", attr)),
            ExpressionAttributeValues = Item((":p", prefix), (":t", S(attr))),
        });

        async Task<(string? Code, string? Message)> CodeAndMessageOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();

        var got = await CodeAndMessageOf(() => TagIfPrefixed("label", Bool(true)));
        Ensure(
            Py.Equal(got, ("ValidationException", OperandTypeMsg)),
            $"begins_with with a Boolean prefix operand answered {Py.Repr(got)}");

        var onBool = await CodeAndMessageOf(() => TagIfPrefixed("active", S("tr")));
        Ensure(
            Py.Equal(onBool, ConditionFailed),
            $"begins_with of a String prefix against a stored Boolean answered {Py.Repr(onBool)}");
        var untouched = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(untouched, stored), $"after both refusals the item read back as {Py.Repr(untouched)}");

        await TagIfPrefixed("label", S("true"));
        var final = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(stored, StringComparer.Ordinal) { ["tagged"] = S("label") };
        Ensure(
            Py.Equal(final, expected),
            $"after the String-prefix update held the item read back as {Py.Repr(final)}");
    }
}
