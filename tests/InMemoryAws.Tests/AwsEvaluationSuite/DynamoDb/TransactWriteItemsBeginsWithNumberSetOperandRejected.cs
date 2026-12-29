// Translated from behavioral/dynamodb/check_transact_write_items_begins_with_number_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-begins-with-number-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsBeginsWithNumberSetOperandRejected
{
    private const string Check = "transact-write-items-begins-with-number-set-operand-rejected";

    /// <summary>
    /// TransactWriteItems refuses an Update whose begins_with operand is a Number Set with
    /// ValidationException and writes neither action; a String operand commits both.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-begins-with-number-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbw-");
        await ddb.CreateKeyedTable(table, "route", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var line = Item(("route", S("line-7")), ("code", S("7X-north")), ("open", Bool(false)));
        await ddb.PutItemAsync(table, line);
        var logKey = Item(("route", S("log-line-7")));

        Task<TransactWriteItemsResponse> OpenLine(AttributeValue prefix) => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = Spread(logKey, ("event", S("opened"))) } },
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = Item(("route", line["route"])),
                        UpdateExpression = "SET #open = :yes",
                        ConditionExpression = "begins_with(#code, :pre)",
                        ExpressionAttributeNames = Names(("#open", "open"), ("#code", "code")),
                        ExpressionAttributeValues = Item((":yes", Bool(true)), (":pre", prefix)),
                    },
                },
            ],
        });

        var got = await RefusedWith(
            () => OpenLine(NS("7")),
            answer => $"the transaction was expected to be refused but returned {answer}");
        Ensure(
            got == (
                "ValidationException",
                "Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: NS"),
            $"begins_with with a Number Set operand in a transaction answered {Py.Repr(got)}");

        var kept = await ddb.ConsistentItem(table, Item(("route", line["route"])));
        Ensure(Py.Equal(kept, line), $"the refused transaction changed the item: {Py.Repr(kept)}");
        var noLog = await ddb.ConsistentItem(table, logKey);
        Ensure(noLog is null, $"the refused transaction wrote its Put: {Py.Repr(noLog)}");

        // The legal neighbour: a String prefix of the String attribute commits both actions.
        await OpenLine(S("7X"));
        var opened = await ddb.ConsistentItem(table, Item(("route", line["route"])));
        Ensure(Py.Equal(opened, Spread(line, ("open", Bool(true)))), $"the committed Update left {Py.Repr(opened)}");
        var log = await ddb.ConsistentItem(table, logKey);
        Ensure(Py.Equal(log, Spread(logKey, ("event", S("opened")))), $"the committed Put reads {Py.Repr(log)}");
    }
}
