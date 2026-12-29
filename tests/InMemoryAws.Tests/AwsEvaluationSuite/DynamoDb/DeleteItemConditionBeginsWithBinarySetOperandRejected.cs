// Translated from behavioral/dynamodb/check_delete_item_condition_begins_with_binary_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-condition-begins-with-binary-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemConditionBeginsWithBinarySetOperandRejected
{
    private const string Check = "delete-item-condition-begins-with-binary-set-operand-rejected";

    /// <summary>
    /// A DeleteItem ConditionExpression whose begins_with operand is a Binary Set is refused as a
    /// ValidationException and the item survives; a single Binary prefix of the value deletes it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-condition-begins-with-binary-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-delbs-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("doc", S("scan-0031")));
        var stored = key.With(("magic", B("%PDF-1.7")));
        await ddb.PutItemAsync(table, stored);

        Task<DeleteItemResponse> Remove(AttributeValue prefix) => ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = key,
            ConditionExpression = "begins_with(magic, :sig)",
            ExpressionAttributeValues = Item((":sig", prefix)),
            ReturnValues = ReturnValue.ALL_OLD,
        });

        var got = await RefusedWith(
            () => Remove(BS("%PDF"u8.ToArray())),
            result => $"DeleteItem was expected to be refused but returned {result}");
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: BS"),
            $"a Binary Set begins_with operand on DeleteItem answered {Py.Repr(got)}");

        var survivor = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(survivor, stored), $"after the refused delete the item reads {Py.Repr(survivor)}, expected {Py.Repr(stored)}");

        var old = (await Remove(B("%PDF"))).Attributes;
        Ensure(Py.Equal(old, stored), $"the Binary-prefix delete returned old attributes {Py.Repr(old)}, expected {Py.Repr(stored)}");
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"the item is still readable after its delete applied: {Py.Repr(gone)}");
    }
}
