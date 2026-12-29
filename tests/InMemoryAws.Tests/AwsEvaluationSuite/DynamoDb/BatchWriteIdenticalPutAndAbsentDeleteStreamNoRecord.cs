// Translated from behavioral/dynamodb/check_batch_write_identical_put_and_absent_delete_stream_no_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-identical-put-and-absent-delete-stream-no-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteIdenticalPutAndAbsentDeleteStreamNoRecord
{
    private const string Check = "batch-write-identical-put-and-absent-delete-stream-no-record";

    /// <summary>
    /// In one BatchWriteItem, a PutRequest of an item identical to the stored one and a
    /// DeleteRequest of a key holding no item stream no record; the new item's PutRequest in the
    /// same batch streams its INSERT.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-identical-put-and-absent-delete-stream-no-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var (table, arn) = await StreamedTable(
            ctx, ddb, "sim2real-bwnoop-", "code", Check,
            status => $"table status {Py.Repr(status)}, stream ARN never published");

        var same = Item(("code", S("same")));
        var absent = Item(("code", S("absent")));
        var fresh = Item(("code", S("fresh")));
        var stored = same.With(("size", N("12")), ("tone", S("amber")));
        await ddb.PutItemAsync(table, stored);
        var added = fresh.With(("size", N("1")));

        await Batch(ddb, table,
        [
            new WriteRequest { PutRequest = new PutRequest { Item = stored } },
            new WriteRequest { DeleteRequest = new DeleteRequest { Key = absent } },
            new WriteRequest { PutRequest = new PutRequest { Item = added } },
        ]);
        foreach (var (key, want) in new[] { (same, stored), (absent, null), (fresh, added) })
        {
            var got = await ddb.ConsistentItem(table, key);
            Ensure(Py.Equal(got, want), $"after the batch, key {Py.Repr(key)} must hold {Py.Repr(want)}, GetItem gave {Py.Repr(got)}");
        }

        // Records of one item keep write order: a record from the batch for either key would come
        // before the record of the change made to it here.
        var changed = stored.With(("size", N("13")));
        await ddb.PutItemAsync(table, changed);
        var later = absent.With(("size", N("5")));
        await ddb.PutItemAsync(table, later);

        var recs = await ReadStream(
            new DynamoDbStreamShardReader(ctx.DynamoStreams, arn),
            rs => ForKey(rs, fresh).Count > 0 && ForKey(rs, absent).Count > 0
                && ForKey(rs, same).Any(r => Py.Equal(r.Dynamodb.NewImage, changed)),
            StreamWaitSeconds(ctx),
            "stream never held the awaited records; saw ");
        var sameRecs = NamesAndNewImages(ForKey(recs, same));
        Ensure(
            Py.Equal(sameRecs, new[] { ("INSERT", stored), ("MODIFY", changed) }),
            "the identical PutRequest must stream nothing between the item's INSERT and its real " +
            $"change, got {Py.Repr(sameRecs)}");
        var absentRecs = NamesAndNewImages(ForKey(recs, absent));
        Ensure(
            Py.Equal(absentRecs, new[] { ("INSERT", later) }),
            $"the DeleteRequest of a key holding no item must stream nothing, got {Py.Repr(absentRecs)}");
        var freshRecs = NamesAndNewImages(ForKey(recs, fresh));
        Ensure(
            Py.Equal(freshRecs, new[] { ("INSERT", added) }),
            $"the batch's new item must stream one INSERT of what it wrote, got {Py.Repr(freshRecs)}");
    }

    /// <summary>BatchWriteItem, resending any UnprocessedItems a bounded number of times.</summary>
    private static async Task Batch(IAmazonDynamoDB ddb, string table, List<WriteRequest> requests)
    {
        var pending = new Dictionary<string, List<WriteRequest>> { [table] = requests };
        for (var attempt = 0; attempt < 6; attempt++)
        {
            pending = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = pending })).UnprocessedItems ?? [];
            if (pending.Count == 0)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * Math.Pow(2, attempt))));
        }

        throw Fail($"BatchWriteItem left {Py.Repr(BotoRequestItems(pending))} unprocessed after 6 attempts");
    }
}
