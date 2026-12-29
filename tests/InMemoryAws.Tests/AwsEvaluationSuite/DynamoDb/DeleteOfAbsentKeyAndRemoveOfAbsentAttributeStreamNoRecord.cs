// Translated from behavioral/dynamodb/check_delete_of_absent_key_and_remove_of_absent_attribute_stream_no_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-of-absent-key-and-remove-of-absent-attribute-stream-no-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteOfAbsentKeyAndRemoveOfAbsentAttributeStreamNoRecord
{
    private const string Check = "delete-of-absent-key-and-remove-of-absent-attribute-stream-no-record";

    /// <summary>
    /// A DeleteItem of a key holding no item and an UpdateItem removing only absent attributes
    /// change nothing and stream no record, while a REMOVE of every non-key attribute streams a MODIFY
    /// whose NewImage is the bare key.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-of-absent-key-and-remove-of-absent-attribute-stream-no-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var (table, arn) = await StreamedTable(
            ctx, ddb, "sim2real-noop-", "sku", Check,
            status => $"the table stayed {Py.Repr(status)} without an active stream");

        var kept = Item(("sku", S("kettle-4")));
        var ghost = Item(("sku", S("never-stored")));
        var full = kept.With(("colour", S("red")), ("stock", N("9")));
        await ddb.PutItemAsync(table, full);

        var gone = await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = ghost, ReturnValues = ReturnValue.ALL_OLD });
        Ensure(
            gone.Attributes is null,
            $"deleting a key that holds no item has no old item to return, got {Py.Repr(gone.Attributes)}");
        var noop = await Remove(ddb, table, kept, "REMOVE weight, origin");
        Ensure(
            Py.Equal(noop.Attributes, full),
            $"removing attributes the item lacks must leave it as stored, got {Py.Repr(noop.Attributes)}");

        var stripped = await Remove(ddb, table, kept, "REMOVE colour, stock");
        Ensure(
            Py.Equal(stripped.Attributes, kept),
            $"removing every non-key attribute must leave only the key, got {Py.Repr(stripped.Attributes)}");
        var read = await ddb.ConsistentItem(table, kept);
        Ensure(Py.Equal(read, kept), $"the stripped item must still exist as its bare key, GetItem gave {Py.Repr(read)}");

        // A later write to the absent key: its records keep write order, so a record of the earlier
        // delete would come before this INSERT.
        var later = ghost.With(("colour", S("blue")));
        await ddb.PutItemAsync(table, later);

        var recs = await ReadStream(
            new DynamoDbStreamShardReader(ctx.DynamoStreams, arn),
            rs => ForKey(rs, ghost).Count > 0 && ForKey(rs, kept).Any(r => Py.Equal(r.Dynamodb.NewImage, kept)),
            StreamWaitSeconds(ctx),
            "expected records never arrived; stream holds ");
        var ghostRecs = ForKey(recs, ghost);
        Ensure(
            Py.Equal(NamesAndNewImages(ghostRecs), new[] { ("INSERT", later) }),
            "the key that held no item must stream only the later put's INSERT; got " +
            Py.Repr(ghostRecs.Select(r => (r.EventName?.Value, r.Dynamodb.OldImage)).ToList()));
        var keptRecs = ForKey(recs, kept);
        var names = keptRecs.Select(r => r.EventName?.Value).ToList();
        Ensure(
            names.SequenceEqual(["INSERT", "MODIFY"]),
            $"the item must stream its put and one MODIFY for the real REMOVE only, got {Py.Repr(names)}");
        var change = keptRecs[1].Dynamodb;
        Ensure(
            Py.Equal(change.OldImage, full) && Py.Equal(change.NewImage, kept),
            "the MODIFY must carry the full item as OldImage and the bare key as NewImage, got " +
            Py.Repr((change.OldImage, change.NewImage)));
    }

    private static Task<UpdateItemResponse> Remove(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> key, string expression) =>
        ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table, Key = key, UpdateExpression = expression, ReturnValues = ReturnValue.ALL_NEW,
        });
}
