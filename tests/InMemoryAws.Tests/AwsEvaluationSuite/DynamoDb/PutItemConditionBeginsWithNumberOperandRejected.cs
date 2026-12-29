// Translated from behavioral/dynamodb/check_put_item_condition_begins_with_number_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-condition-begins-with-number-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemConditionBeginsWithNumberOperandRejected
{
    private const string Check = "put-item-condition-begins-with-number-operand-rejected";

    /// <summary>
    /// A PutItem ConditionExpression whose begins_with operand is a Number is refused as a
    /// ValidationException and the stored item is kept; the same digits as a String replace it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-condition-begins-with-number-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-putbwn-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("bolt-m8")));
        var original = key.Plus(("lot", S("2207-east")), ("qty", N("40")));
        await ddb.PutItemAsync(table, original);

        Task<PutItemResponse> Replace(AttributeValue prefix, string qty) =>
            ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = key.Plus(("lot", S("2207-east")), ("qty", N(qty))),
                ConditionExpression = "begins_with(lot, :lead)",
                ExpressionAttributeValues = Item((":lead", prefix)),
            });

        var got = (await Refusal(
            () => Replace(N("2207"), "41"),
            output => $"PutItem was expected to be refused but returned {output}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: N"),
            $"a Number begins_with operand on PutItem answered {Py.Repr(got)}");

        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, original), $"the refused PutItem changed the item to {Py.Repr(kept)}, expected {Py.Repr(original)}");

        await Replace(S("2207"), "42");
        var after = await ddb.ConsistentItem(table, key);
        var expected = original.Plus(("qty", N("42")));
        Ensure(Py.Equal(after, expected), $"the String-prefix PutItem left {Py.Repr(after)}, expected {Py.Repr(expected)}");
    }
}
