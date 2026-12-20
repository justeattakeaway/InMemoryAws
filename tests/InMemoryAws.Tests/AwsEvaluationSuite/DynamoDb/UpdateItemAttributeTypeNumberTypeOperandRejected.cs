// Translated from behavioral/dynamodb/check_update_item_attribute_type_number_type_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-number-type-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeNumberTypeOperandRejected
{
    private const string Check = "update-item-attribute-type-number-type-operand-rejected";

    /// <summary>
    /// attribute_type takes its type name only as a String value: a Number operand is refused as a
    /// ValidationException and the item is untouched, while the name "N" as a String applies the update.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-number-type-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atnum-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("stock-line")));
        await ddb.PutItemAsync(table, Item(("pk", S("stock-line")), ("qty", N("7")), ("rev", N("0"))));

        Task<UpdateItemResponse> GuardedBump(AttributeValue kind) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #r = #r + :step",
            ConditionExpression = "attribute_type(#q, :kind)",
            ExpressionAttributeNames = Names(("#r", "rev"), ("#q", "qty")),
            ExpressionAttributeValues = Item((":step", N("1")), (":kind", kind)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<string> StoredRev() => (await ddb.ConsistentItem(table, key))!["rev"].N;

        var got = await RefusedWith(() => GuardedBump(N("1")), answer => $"the call should have been refused but was applied: {answer}");
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
                "operator or function; operator or function: attribute_type, operand type: N")),
            $"attribute_type with a Number type operand answered {Py.Repr(got)}");
        var rev = await StoredRev();
        Ensure(rev == "0", $"the refused update left rev at {Py.Repr(rev)}, expected '0'");

        var applied = await GuardedBump(S("N"));
        Ensure(
            Py.Equal(applied.Attributes, Item(("rev", N("1")))),
            $"attribute_type(qty, 'N') on a Number attribute returned {Py.Repr(applied.Attributes)}");
        rev = await StoredRev();
        Ensure(rev == "1", $"after the accepted update rev reads {Py.Repr(rev)}, expected '1'");
    }
}
