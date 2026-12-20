// Translated from behavioral/dynamodb/check_transact_update_set_arithmetic_on_stored_binary_cancels_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-update-set-arithmetic-on-stored-binary-cancels-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactUpdateSetArithmeticOnStoredBinaryCancelsRejected
{
    private const string Check = "transact-update-set-arithmetic-on-stored-binary-cancels-rejected";
    private const string BadOperand = "An operand in the update expression has an incorrect data type";

    private static readonly (string?, string?) Cancelled = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[ValidationError, None]");

    /// <summary>
    /// In TransactWriteItems, SET x = x + :n and x - :n on a stored Binary x cancel the transaction
    /// on that member with ValidationError and write nothing; the same arithmetic on a Number commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-update-set-arithmetic-on-stored-binary-cancels-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txbin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 40.0), _ => "the table did not become ACTIVE within the wait");

        var key = Item(("pk", S("blob-holder")));
        Dictionary<string, AttributeValue> Original(string stock) =>
            Item(("pk", S("blob-holder")), ("digest", B(new byte[] { 0x00, 0x07, 0xfe })), ("stock", N(stock)));
        await ddb.PutItemAsync(table, Original("12"));
        var logKey = Item(("pk", S("ledger")));

        TransactWriteItemsRequest Batch(string expression) => new()
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table, Key = key, UpdateExpression = expression, ExpressionAttributeValues = Item((":n", N("5"))),
                    },
                },
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S("ledger")), ("entry", S("written"))) } },
            ],
        };

        foreach (var expression in new[] { "SET digest = digest + :n", "SET digest = digest - :n" })
        {
            var resp = await Refusal(
                () => ddb.TransactWriteItemsAsync(Batch(expression)),
                output => $"arithmetic on a binary attribute committed: {output}");
            var got = resp.CodeAndMessage();
            Ensure(got == Cancelled, $"{Py.Repr(expression)} answered {Py.Repr(got)}, expected {Py.Repr(Cancelled)}");
            var reasons = resp.BotoReasons();
            Ensure(
                Py.Equal(reasons, new List<Dictionary<string, object?>> { Reason("ValidationError", BadOperand), Reason("None") }),
                $"{Py.Repr(expression)} reported cancellation reasons {Py.Repr(reasons)}");
            var held = await ddb.ConsistentItem(table, key);
            Ensure(Py.Equal(held, Original("12")), $"after the cancelled {Py.Repr(expression)} the item read {Py.Repr(held)}");
            var ledger = await ddb.ConsistentItem(table, logKey);
            Ensure(ledger is null, $"the cancelled {Py.Repr(expression)} wrote its Put: {Py.Repr(ledger)}");
        }

        await ddb.TransactWriteItemsAsync(Batch("SET stock = stock - :n"));
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, Original("7")), $"12 - 5 on a Number left the item {Py.Repr(item)}");
        var written = await ddb.ConsistentItem(table, logKey);
        Ensure(Py.Equal(written, Item(("pk", S("ledger")), ("entry", S("written")))), $"the committed Put read {Py.Repr(written)}");
    }
}
