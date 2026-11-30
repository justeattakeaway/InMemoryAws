// Translated from behavioral/dynamodb/check_transact_delete_unknown_return_values_on_condition_check_failure_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-delete-unknown-return-values-on-condition-check-failure-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactDeleteUnknownReturnValuesOnConditionCheckFailureRejected
{
    private const string Check = "transact-delete-unknown-return-values-on-condition-check-failure-rejected";

    /// <summary>
    /// A transactional Delete whose ReturnValuesOnConditionCheckFailure is not ALL_OLD or NONE is
    /// refused and the item survives; ALL_OLD returns the item on a failed condition, then deletes it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-delete-unknown-return-values-on-condition-check-failure-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txrv-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
                await ddb.DeleteTableAsync(table);
                await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("order-7")));
        var item = Item(("pk", S("order-7")), ("qty", N("3")), ("state", S("open")));
        await ddb.PutItemAsync(table, item);

        Task<TransactWriteItemsResponse> DeleteWhen(string state, string returns) => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Delete = new Delete
                    {
                        TableName = table,
                        Key = key,
                        ConditionExpression = "#s = :s",
                        ExpressionAttributeNames = Names(("#s", "state")),
                        ExpressionAttributeValues = Item((":s", S(state))),
                        ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure(returns),
                    },
                },
            ],
        });
        static string Accepted(string output) => $"the call was accepted but should have been refused: {output}";

        // ALL_NEW is a ReturnValue of other writes but not of a condition check failure.
        var got = (await Refusal(() => DeleteWhen("open", "ALL_NEW"), Accepted)).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'ALL_NEW' at " +
                "'transactItems.1.member.delete.returnValuesOnConditionCheckFailure' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [ALL_OLD, NONE]"),
            $"ReturnValuesOnConditionCheckFailure ALL_NEW answered {Py.Repr(got)}");

        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, item), $"after the refused delete the item reads {Py.Repr(kept)}, expected {Py.Repr(item)}");

        // Positive controls: ALL_OLD hands back the item when the condition fails ...
        var resp = await Refusal(() => DeleteWhen("closed", "ALL_OLD"), Accepted);
        got = resp.CodeAndMessage();
        Ensure(
            got == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[ConditionalCheckFailed]"),
            $"a failed condition with ALL_OLD answered {Py.Repr(got)}");
        var reasons = resp.BotoReasons();
        Ensure(
            reasons is { Count: > 0 } && Equals(reasons[0].GetValueOrDefault("Code"), "ConditionalCheckFailed"),
            $"CancellationReasons were {Py.Repr(reasons)}");
        Ensure(
            Py.Equal(reasons[0].GetValueOrDefault("Item"), item),
            $"ALL_OLD returned {Py.Repr(reasons[0].GetValueOrDefault("Item"))}, expected {Py.Repr(item)}");

        // ... and deletes it when the condition holds.
        await DeleteWhen("open", "ALL_OLD");
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"the accepted delete left the item: {Py.Repr(gone)}");
    }
}
