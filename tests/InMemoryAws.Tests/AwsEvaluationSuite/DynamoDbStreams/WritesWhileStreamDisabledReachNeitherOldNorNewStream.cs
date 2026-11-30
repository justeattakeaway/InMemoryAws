// Translated from behavioral/dynamodbstreams/check_writes_while_stream_disabled_reach_neither_old_nor_new_stream.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBStreams;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Reader = InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamShardReader;
using Streams = Amazon.DynamoDBStreams.Model;
using KeyType = Amazon.DynamoDBv2.KeyType;
using StreamViewType = Amazon.DynamoDBv2.StreamViewType;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.writes-while-stream-disabled-reach-neither-old-nor-new-stream</summary>
[Category("AwsEvaluationSuite")]
public sealed class WritesWhileStreamDisabledReachNeitherOldNorNewStream
{
    private const string Check = "writes-while-stream-disabled-reach-neither-old-nor-new-stream";

    /// <summary>A wait's length in seconds, taken from the runner's remaining time with a floor.</summary>
    private static double Allowance(FidelityContext ctx, double spareSeconds = 50.0, double minimumSeconds = 20.0) =>
        Math.Max(minimumSeconds, ctx.TimeLeftSeconds - spareSeconds);

    /// <summary>Call probe() until accept(value); raise naming <paramref name="what"/> and the last value on timeout.</summary>
    private static async Task<T> Until<T>(Func<Task<T>> probe, Func<T, bool> accept, string what, double budgetSeconds)
    {
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var value = await probe();
            if (accept(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow > stop)
            {
                throw Fail($"{what} did not happen within {budgetSeconds:0}s; last {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>ENABLED, with shards, and every shard hands out an iterator (it can lag the status).</summary>
    private static async Task<bool> Readable(IAmazonDynamoDBStreams streams, string arn)
    {
        if (await Reader.Status(streams, arn) != "ENABLED")
        {
            return false;
        }

        var ids = await Reader.ShardIds(streams, arn);
        try
        {
            foreach (var shard in ids)
            {
                await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
                {
                    StreamArn = arn,
                    ShardId = shard,
                    ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
                });
            }
        }
        catch (Streams.ResourceNotFoundException)
        {
            return false;
        }

        return ids.Count > 0;
    }

    /// <summary>Every record of a disabled stream: each closed shard read until its iterator ends.</summary>
    private static async Task<List<Streams.Record>> ReadClosedStream(IAmazonDynamoDBStreams streams, string arn, double budgetSeconds)
    {
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        var records = new List<Streams.Record>();
        foreach (var shard in await Reader.ShardIds(streams, arn))
        {
            var it = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
            {
                StreamArn = arn,
                ShardId = shard,
                ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
            })).ShardIterator;
            while (!string.IsNullOrEmpty(it))
            {
                var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = it });
                records.AddRange(page.Records ?? []);
                it = page.NextShardIterator;
                if (!string.IsNullOrEmpty(it) && FidelityTime.UtcNow > stop)
                {
                    throw Fail($"closed shard {shard} still had an iterator after {budgetSeconds:0}s");
                }
            }
        }

        return records;
    }

    /// <summary>Records of an enabled stream from TRIM_HORIZON on every shard, until done(records).</summary>
    private static Task<List<Streams.Record>> ReadOpenStream(IAmazonDynamoDBStreams streams, string arn, Func<List<Streams.Record>, bool> done, double budgetSeconds) =>
        new Reader(streams, arn).Until(done, budgetSeconds, "the enabled stream never held the expected records in");

    private static Task<TableDescription> TableActive(IAmazonDynamoDB ddb, string table, double budgetSeconds) =>
        Until(async () => (await ddb.DescribeTableAsync(table)).Table, t => t.TableStatus?.Value == "ACTIVE",
            $"table {table} returning to ACTIVE", budgetSeconds);

    /// <summary>
    /// A write made while a table's stream is disabled is in neither the closed old stream nor
    /// the re-enabled new one, whose first record of that item is the next change, from that write.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Streams.html
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.writes-while-stream-disabled-reach-neither-old-nor-new-stream")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var table = FidelityContext.UniqueName("sim2real-offgap-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("acct", ScalarAttributeType.S)],
            KeySchema = [new("acct", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 25));
        await TableActive(ddb, table, Allowance(ctx));
        var oldArn = created.TableDescription.LatestStreamArn;
        await Until(() => Readable(streams, oldArn), ok => ok, "the first stream becoming readable", Allowance(ctx));

        var before = Item(("acct", S("ledger-before")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("acct", S("ledger-before")), ("bal", N("10"))) });
        await ReadOpenStream(streams, oldArn, rs => Reader.ForKey(rs, before).Count > 0, Allowance(ctx));

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, StreamSpecification = new StreamSpecification { StreamEnabled = false } });
        await Until(() => Reader.Status(streams, oldArn), s => s == "DISABLED", "the first stream reaching DISABLED", Allowance(ctx));
        await TableActive(ddb, table, Allowance(ctx));

        var gap = Item(("acct", S("ledger-offline")));
        var offlineItem = Item(("acct", S("ledger-offline")), ("bal", N("20")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = offlineItem });
        Ensure(Py.Equal(await ddb.ConsistentItem(table, gap), offlineItem),
            "the write made while the stream is disabled must still land in the table");

        var turnedOn = await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
        });
        var newArn = turnedOn.TableDescription.LatestStreamArn;
        Ensure(!string.IsNullOrEmpty(newArn) && newArn != oldArn,
            $"re-enabling must name a new stream, got {(newArn == oldArn ? "the same ARN" : Py.Repr(newArn))}");
        await Until(() => Readable(streams, newArn), ok => ok, "the new stream becoming readable", Allowance(ctx));
        await TableActive(ddb, table, Allowance(ctx));

        // The next change to the same item: per-item ordering puts any record of the offline write
        // ahead of this one on the new stream.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = gap,
            UpdateExpression = "SET bal = :b",
            ExpressionAttributeValues = Item((":b", N("21"))),
        });
        var fresh = await ReadOpenStream(streams, newArn, rs => Reader.ForKey(rs, gap).Count > 0, Allowance(ctx));
        var keyed = fresh.Select(r => (r.EventName?.Value, (object)r.Dynamodb.Keys)).ToList();
        Ensure(Py.Equal(keyed, new[] { ("MODIFY", (object)gap) }),
            "the new stream must hold only the post-enable change, not the offline write or earlier "
            + $"ones; got {Py.Repr(keyed)}");
        var images = fresh[0].Dynamodb;
        Ensure(Py.Equal(images.OldImage, offlineItem),
            $"the change's OldImage must be the item written while disabled, got {Py.Repr(images.OldImage)}");
        Ensure(Py.Equal(images.NewImage, Item(("acct", S("ledger-offline")), ("bal", N("21")))),
            $"the change's NewImage must carry bal 21, got {Py.Repr(images.NewImage)}");

        var closed = await ReadClosedStream(streams, oldArn, Allowance(ctx));
        var oldKeys = closed.Select(r => (r.EventName?.Value, (object)r.Dynamodb.Keys)).ToList();
        Ensure(Py.Equal(oldKeys, new[] { ("INSERT", (object)before) }),
            $"the disabled stream must hold only the write made before it was disabled, got {Py.Repr(oldKeys)}");
    }
}
