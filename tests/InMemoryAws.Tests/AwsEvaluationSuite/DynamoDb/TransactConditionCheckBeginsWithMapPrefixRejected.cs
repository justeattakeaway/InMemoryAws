// Translated from behavioral/dynamodb/check_transact_condition_check_begins_with_map_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-begins-with-map-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckBeginsWithMapPrefixRejected
{
    private const string Check = "transact-condition-check-begins-with-map-prefix-rejected";

    /// <summary>
    /// A TransactWriteItems ConditionCheck whose begins_with prefix is a Map fails the whole call
    /// with ValidationException and no cancellation reasons, so its Put never lands; a String prefix
    /// in the same ConditionCheck commits the Put.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-begins-with-map-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbw-");
        await ddb.CreateKeyedTable(table, "slot", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var guardKey = Item(("slot", S("guard-row")));
        await ddb.PutItemAsync(table, guardKey.Plus(("badge", S("amber-gate-3"))));
        var bookedKey = Item(("slot", S("booking-row")));

        Task<TransactWriteItemsResponse> Book(AttributeValue prefix, string holder) =>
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
                            ConditionExpression = "begins_with(#b, :p)",
                            ExpressionAttributeNames = Names(("#b", "badge")),
                            ExpressionAttributeValues = Item((":p", prefix)),
                        },
                    },
                    new TransactWriteItem { Put = new Put { TableName = table, Item = bookedKey.Plus(("holder", S(holder))) } },
                ],
            });

        var refused = await Refusal(
            () => Book(M(("start", S("amber"))), "map-prefix"),
            reply => $"the transaction was expected to be refused, it returned {reply}");
        Ensure(
            refused.CodeAndMessage() == (
                "ValidationException",
                "Invalid ConditionExpression: " +
                "Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: M"),
            $"a Map prefix in a ConditionCheck answered {Py.Repr(refused.CodeAndMessage())}");
        Ensure(
            refused.CancellationReasons() is null,
            $"a validation refusal carried CancellationReasons {Py.Repr(refused.BotoReasons())}");

        var missing = await ddb.ConsistentItem(table, bookedKey);
        Ensure(missing is null, $"the refused transaction still wrote its Put: {Py.Repr(missing)}");

        // The legal neighbour: the same ConditionCheck with a String prefix the badge starts with.
        await Book(S("amber"), "string-prefix");
        var booked = await ddb.ConsistentItem(table, bookedKey);
        Ensure(
            Py.Equal(booked, bookedKey.Plus(("holder", S("string-prefix")))),
            $"the String-prefix transaction left the booking row as {Py.Repr(booked)}");
        var guard = await ddb.ConsistentItem(table, guardKey);
        Ensure(
            Py.Equal(guard, guardKey.Plus(("badge", S("amber-gate-3")))),
            $"a ConditionCheck changed the item it only reads: {Py.Repr(guard)}");
    }
}
