// Translated from behavioral/dynamodb/check_transact_write_items_update_add_onto_stored_null_cancels_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-update-add-onto-stored-null-cancels-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsUpdateAddOntoStoredNullCancelsRejected
{
    private const string Check = "transact-write-items-update-add-onto-stored-null-cancels-rejected";
    private const string MemberReason = "An operand in the update expression has an incorrect data type";
    private const string Cancelled =
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[None, ValidationError]";

    /// <summary>
    /// A TransactWriteItems Update whose ADD meets an attribute stored as NULL cancels the whole
    /// transaction with a ValidationError reason in its slot; the same ADD onto a Number commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-update-add-onto-stored-null-cancels-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txaddnull-");
        await ddb.CreateKeyedTable(table, "order", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 60.0), status => $"table {Py.Repr(table)} stayed {Py.Repr(status)} past the wait");

        var key = Item(("order", S("basket-9")));
        var written = Item(("order", S("basket-9")), ("discount", Null()), ("units", N("1")));
        await ddb.PutItemAsync(table, written);
        var receipt = Item(("order", S("receipt-9")));

        Task<TransactWriteItemsResponse> Transact(string path) => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("order", S("receipt-9")), ("state", S("issued"))) } },
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = key,
                        UpdateExpression = "ADD #p :n",
                        ExpressionAttributeNames = Names(("#p", path)),
                        ExpressionAttributeValues = Item((":n", N("2"))),
                    },
                },
            ],
        });

        var error = await Refusal(() => Transact("discount"), reply => $"the transaction with an ADD onto NULL committed: {reply}");
        var (code, message) = error.CodeAndMessage();
        Ensure(
            (code, message) == ("TransactionCanceledException", Cancelled),
            $"the transaction answered {Py.Repr((code, message))}, expected TransactionCanceledException with {Py.Repr(Cancelled)}");
        var reasons = error.BotoReasons() ?? [];
        Ensure(
            Py.Equal(reasons, new List<Dictionary<string, object?>> { Reason("None"), Reason("ValidationError", MemberReason) }),
            $"CancellationReasons were {Py.Repr(reasons)}");
        var missing = await ddb.ConsistentItem(table, receipt);
        Ensure(missing is null, $"the Put of a cancelled transaction landed: {Py.Repr(missing)}");
        var after = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(after, written), $"the cancelled Update changed the item to {Py.Repr(after)}");

        // Legal neighbour: the identical transaction aimed at the Number attribute commits.
        await Transact("units");
        var issued = await ddb.ConsistentItem(table, receipt);
        Ensure(Py.Equal(issued, Item(("order", S("receipt-9")), ("state", S("issued")))), $"the committed transaction's Put reads {Py.Repr(issued)}");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("order", S("basket-9")), ("discount", Null()), ("units", N("3")))),
            $"after the committed ADD the item reads {Py.Repr(final)}, expected units 3 and discount NULL");
    }
}
