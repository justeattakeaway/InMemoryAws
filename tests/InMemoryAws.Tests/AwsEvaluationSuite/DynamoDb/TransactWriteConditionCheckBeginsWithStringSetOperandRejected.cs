// Translated from behavioral/dynamodb/check_transact_write_condition_check_begins_with_string_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-condition-check-begins-with-string-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteConditionCheckBeginsWithStringSetOperandRejected
{
    private const string Check = "transact-write-condition-check-begins-with-string-set-operand-rejected";

    /// <summary>
    /// A TransactWriteItems ConditionCheck whose begins_with prefix is a String Set is refused as
    /// invalid and the Put beside it is not written; a String prefix commits both.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-condition-check-begins-with-string-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbwss-");
        await ddb.CreateKeyedTable(table, "slot", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var guard = Item(("slot", S("route-a")));
        var booked = Item(("slot", S("booking-a")));
        await ddb.PutItemAsync(table, guard.Plus(("region", S("west-coast"))));

        Task<TransactWriteItemsResponse> Book(AttributeValue prefix) =>
            ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem
                    {
                        ConditionCheck = new ConditionCheck
                        {
                            TableName = table,
                            Key = guard,
                            ConditionExpression = "begins_with(#r, :pre)",
                            ExpressionAttributeNames = Names(("#r", "region")),
                            ExpressionAttributeValues = Item((":pre", prefix)),
                        },
                    },
                    new TransactWriteItem { Put = new Put { TableName = table, Item = booked.Plus(("seat", N("12"))) } },
                ],
            });

        var got = (await Refusal(
            () => Book(SS("west", "east")),
            output => $"the transaction was expected to be refused but returned {output}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: SS"),
            $"a String Set begins_with prefix in a ConditionCheck answered {Py.Repr(got)}");
        var absent = await ddb.ConsistentItem(table, booked);
        Ensure(absent is null, $"the refused transaction wrote its Put: {Py.Repr(absent)}");

        await Book(S("west"));
        var written = await ddb.ConsistentItem(table, booked);
        Ensure(
            Py.Equal(written, booked.Plus(("seat", N("12")))),
            $"a String prefix ConditionCheck committed but the Put reads {Py.Repr(written)}");
    }
}
