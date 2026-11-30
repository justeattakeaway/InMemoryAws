// Translated from behavioral/dynamodb/check_transact_update_return_values_on_condition_failure_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-update-return-values-on-condition-failure-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactUpdateReturnValuesOnConditionFailureOutsideEnumRejected
{
    private const string Check = "transact-update-return-values-on-condition-failure-outside-enum-rejected";

    /// <summary>
    /// A transactional Update whose ReturnValuesOnConditionCheckFailure is not ALL_OLD or NONE
    /// is refused without writing; ALL_OLD returns the stored item on a failed condition.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-update-return-values-on-condition-failure-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txrv-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("acct", S("A-100")));
        var stored = Item(("acct", S("A-100")), ("balance", N("40")));
        await ddb.PutItemAsync(table, stored);

        Task<TransactWriteItemsResponse> Debit(string expected, string onFailure) => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = key,
                        UpdateExpression = "SET balance = :next",
                        ConditionExpression = "balance = :seen",
                        ExpressionAttributeValues = Item((":next", N("25")), (":seen", N(expected))),
                        ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure(onFailure),
                    },
                },
            ],
        });
        async Task<string> Balance() => (await ddb.ConsistentItem(table, key))!["balance"].N;
        static string Accepted(string result) => $"the transaction was accepted: {result}";

        // The condition holds here, so only the enum value can stop the write.
        var err = await Refusal(() => Debit("40", "ALL_NEW"), Accepted);
        var got = err.CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'ALL_NEW' at " +
                "'transactItems.1.member.update.returnValuesOnConditionCheckFailure' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [ALL_OLD, NONE]"),
            $"ReturnValuesOnConditionCheckFailure=ALL_NEW was answered with {Py.Repr(got)}");
        Ensure(await Balance() == "40", $"the refused transaction changed the balance to {Py.Repr(await Balance())}");

        err = await Refusal(() => Debit("99", "ALL_OLD"), Accepted);
        var reasons = err.BotoReasons();
        Ensure(err.Code == "TransactionCanceledException", $"a failed condition gave {Py.Repr(err.Code)}");
        Ensure(
            err.Message == "Transaction cancelled, please refer cancellation reasons for specific reasons [ConditionalCheckFailed]",
            $"cancellation message was {Py.Repr(err.Message)}");
        Ensure(
            Py.Equal(reasons, new[] { Reason("ConditionalCheckFailed", "The conditional request failed", stored) }),
            $"ALL_OLD cancellation reasons were {Py.Repr(reasons)}");
        Ensure(await Balance() == "40", $"the cancelled transaction changed the balance to {Py.Repr(await Balance())}");

        await Debit("40", "ALL_OLD");
        Ensure(await Balance() == "25", $"the accepted transaction left the balance at {Py.Repr(await Balance())}");
    }
}
