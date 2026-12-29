// Translated from behavioral/dynamodb/check_cancelled_transaction_rejected_and_streams_no_record_for_its_put.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.cancelled-transaction-rejected-and-streams-no-record-for-its-put</summary>
[Category("AwsEvaluationSuite")]
public sealed class CancelledTransactionRejectedAndStreamsNoRecordForItsPut
{
    private const string Check = "cancelled-transaction-rejected-and-streams-no-record-for-its-put";

    /// <summary>
    /// A TransactWriteItems whose ConditionCheck fails is refused with TransactionCanceledException,
    /// stores nothing and streams no record for its Put; the same transaction succeeds once the
    /// condition holds, and only that Put reaches the stream.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.cancelled-transaction-rejected-and-streams-no-record-for-its-put")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var (table, arn) = await StreamedTable(
            ctx, ddb, "sim2real-txs-", "id", Check,
            status => $"table never became ACTIVE with a stream: {Py.Repr(status)}");
        var tail = new DynamoDbStreamShardReader(ctx.DynamoStreams, arn);

        var gate = Item(("id", S("gate")));
        var order = Item(("id", S("order-17")));
        await ddb.PutItemAsync(table, gate.With(("state", S("closed"))));
        var placed = order.With(("qty", N("3")), ("sku", S("lamp")));

        Task<TransactWriteItemsResponse> Transact() => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = placed } },
                new TransactWriteItem
                {
                    ConditionCheck = new ConditionCheck
                    {
                        TableName = table,
                        Key = gate,
                        ConditionExpression = "#s = :open",
                        ExpressionAttributeNames = Names(("#s", "state")),
                        ExpressionAttributeValues = Item((":open", S("open"))),
                    },
                },
            ],
        });

        var err = await Refusal(Transact, result => $"the transaction against a closed gate succeeded: {result}");
        var got = err.CodeAndMessage();
        Ensure(
            got == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[None, ConditionalCheckFailed]"),
            $"the cancelled transaction answered {Py.Repr(got)}");
        var reasons = (err.CancellationReasons() ?? []).Select(r => r.Code).ToList();
        Ensure(
            reasons.SequenceEqual(["None", "ConditionalCheckFailed"]),
            $"CancellationReasons must list one code per action in request order, got {Py.Repr(reasons)}");
        var stored = await ddb.ConsistentItem(table, order);
        Ensure(stored is null, $"the cancelled transaction's Put must store nothing, found {Py.Repr(stored)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = gate,
            UpdateExpression = "SET #s = :open",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((":open", S("open"))),
        });
        await Transact();
        stored = await ddb.ConsistentItem(table, order);
        Ensure(Py.Equal(stored, placed), $"the accepted transaction must store {Py.Repr(placed)}, found {Py.Repr(stored)}");

        // Records of one item keep write order, so a record of the refused Put would precede this one.
        var opened = gate.With(("state", S("open")));
        var recs = await ReadStream(
            tail,
            rs => ForKey(rs, order).Count > 0 && ForKey(rs, gate).Any(r => Py.Equal(r.Dynamodb.NewImage, opened)),
            StreamWaitSeconds(ctx),
            "the stream never showed the expected records; it holds ");
        var mine = ForKey(recs, order);
        Ensure(
            mine.Select(r => r.EventName?.Value).SequenceEqual(["INSERT"]),
            "the item must reach the stream once, as the accepted transaction's INSERT; got " +
            Py.Repr(NamesAndNewImages(mine)));
        Ensure(
            Py.Equal(mine[0].Dynamodb.NewImage, placed),
            $"the INSERT's NewImage must be the transacted item, got {Py.Repr(mine[0].Dynamodb.NewImage)}");
        Ensure(
            mine[0].Dynamodb.OldImage is null,
            $"an INSERT has no OldImage, got {Py.Repr(mine[0].Dynamodb.OldImage)}");
        var gateNames = ForKey(recs, gate).Select(r => r.EventName?.Value).ToList();
        Ensure(
            gateNames.SequenceEqual(["INSERT", "MODIFY"]),
            "the gate item's records must be its put and its update only (a ConditionCheck writes " +
            $"nothing), got {Py.Repr(gateNames)}");
    }
}
