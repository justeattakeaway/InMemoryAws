// Translated from behavioral/dynamodb/check_transact_condition_check_begins_with_binary_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-begins-with-binary-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckBeginsWithBinarySetOperandRejected
{
    private const string Check = "transact-condition-check-begins-with-binary-set-operand-rejected";

    /// <summary>
    /// A TransactWriteItems ConditionCheck whose begins_with operand is a Binary Set is refused as a
    /// ValidationException and its companion Put never lands; a single Binary prefix commits both.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-begins-with-binary-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbs-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var guardKey = Item(("pk", S("firmware")));
        await ddb.PutItemAsync(table, guardKey.Plus(("image", B([0xca, 0xfe, 0xba, 0xbe]))));
        var markerKey = Item(("pk", S("rollout")));

        Task<TransactWriteItemsResponse> Commit(AttributeValue prefix, string stage) =>
            ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        ConditionCheck = new ConditionCheck
                        {
                            TableName = table,
                            Key = guardKey,
                            ConditionExpression = "begins_with(image, :head)",
                            ExpressionAttributeValues = Item((":head", prefix)),
                        },
                    },
                    new TransactWriteItem { Put = new Put { TableName = table, Item = markerKey.Plus(("stage", S(stage))) } },
                ],
            });

        var got = (await Refusal(
            () => Commit(BS([0xca, 0xfe]), "set-prefix"),
            answer => $"the transaction was expected to be refused but committed: {answer}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: BS"),
            $"a Binary Set begins_with operand in a ConditionCheck answered {Py.Repr(got)}");

        var absent = await ddb.ConsistentItem(table, markerKey);
        Ensure(absent is null, $"the refused transaction still wrote its Put: {Py.Repr(absent)}");

        await Commit(B([0xca, 0xfe]), "byte-prefix");
        var landed = await ddb.ConsistentItem(table, markerKey);
        Ensure(
            Py.Equal(landed, markerKey.Plus(("stage", S("byte-prefix")))),
            $"the Binary-prefix transaction left the marker as {Py.Repr(landed)}");
    }
}
