// Translated from behavioral/dynamodbstreams/check_sequence_number_below_shard_start_reads_from_first_record.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Numerics;
using Amazon.DynamoDBStreams;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;
using KeyType = Amazon.DynamoDBv2.KeyType;
using StreamViewType = Amazon.DynamoDBv2.StreamViewType;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.sequence-number-below-shard-start-reads-from-first-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class SequenceNumberBelowShardStartReadsFromFirstRecord
{
    private const string Check = "sequence-number-below-shard-start-reads-from-first-record";

    /// <summary>
    /// On an untrimmed shard, a sequence number one below the shard's starting sequence number is
    /// no trimmed read: AT_ and AFTER_SEQUENCE_NUMBER iterators from it both start at the first record.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_streams_GetShardIterator.html
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.sequence-number-below-shard-start-reads-from-first-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsbelow-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("id", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 20));
        var streamArn = created.TableDescription.LatestStreamArn;
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var shards = await OpenShards(streams, streamArn);
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("id", S("first")), ("n", N("11"))) });
        var (holder, first) = await LocateRecord(streams, streamArn, shards, "first");
        var start = shards.First(s => s.ShardId == holder).SequenceNumberRange.StartingSequenceNumber;
        var recordSeq = first.Dynamodb.SequenceNumber;
        Ensure(BigInteger.Parse(recordSeq, CultureInfo.InvariantCulture) >= BigInteger.Parse(start, CultureInfo.InvariantCulture),
            $"the record's sequence number {recordSeq} lies below its shard's start {start}");
        var below = (BigInteger.Parse(start, CultureInfo.InvariantCulture) - 1).ToString(CultureInfo.InvariantCulture).PadLeft(start.Length, '0');

        foreach (var kind in new[] { ShardIteratorType.AT_SEQUENCE_NUMBER, ShardIteratorType.AFTER_SEQUENCE_NUMBER })
        {
            var cursor = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
            {
                StreamArn = streamArn,
                ShardId = holder,
                ShardIteratorType = kind,
                SequenceNumber = below,
            })).ShardIterator;
            var got = await FirstRecords(streams, cursor);
            Ensure(got.Count > 0, $"{kind} one below the shard start returned no record from the shard");
            var head = got[0].Dynamodb;
            Ensure(head.SequenceNumber == recordSeq,
                $"{kind} one below the shard start must begin at the shard's first record "
                + $"{recordSeq}, began at {Py.Repr(head.SequenceNumber)}");
            Ensure(Py.Equal(head.Keys, Item(("id", S("first")))), $"{kind} one below the shard start read keys {Py.Repr(head.Keys)}");
            Ensure(Py.Equal(head.NewImage["n"], N("11")), $"{kind} one below the shard start read image {Py.Repr(head.NewImage)}");
        }

        // The neighbour at the record itself: AFTER it skips the record, AT it includes it.
        var afterOwn = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = streamArn,
            ShardId = holder,
            ShardIteratorType = ShardIteratorType.AFTER_SEQUENCE_NUMBER,
            SequenceNumber = recordSeq,
        })).ShardIterator;
        var later = (await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = afterOwn })).Records ?? [];
        Ensure(later.All(r => r.Dynamodb.SequenceNumber != recordSeq),
            $"AFTER_SEQUENCE_NUMBER at the record's own number returned that record: {Py.Repr(later.Select(r => r.Dynamodb.SequenceNumber).ToList())}");
        var atOwn = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = streamArn,
            ShardId = holder,
            ShardIteratorType = ShardIteratorType.AT_SEQUENCE_NUMBER,
            SequenceNumber = recordSeq,
        })).ShardIterator;
        var own = (await FirstRecords(streams, atOwn)).Select(r => r.Dynamodb.SequenceNumber).Take(1).ToList();
        Ensure(own.SequenceEqual([recordSeq]),
            $"AT_SEQUENCE_NUMBER at the record's own number began at {Py.Repr(own)}, expected {recordSeq}");
    }

    /// <summary>The stream's shards once it is ENABLED and its first shard accepts an iterator.</summary>
    private static async Task<List<Streams.Shard>> OpenShards(IAmazonDynamoDBStreams streams, string streamArn)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        while (true)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = streamArn })).StreamDescription;
            var shards = desc.Shards ?? [];
            if (desc.StreamStatus?.Value == "ENABLED" && shards.Count > 0)
            {
                // A just-enabled stream can briefly answer this before its shards serve.
                var error = await FidelityContext.CaptureError(() => streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
                {
                    StreamArn = streamArn,
                    ShardId = shards[0].ShardId,
                    ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
                }));
                if (error is null)
                {
                    return shards;
                }

                if (error.Code != "ResourceNotFoundException")
                {
                    throw error.Exception;
                }
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"stream never served its shards: status {Py.Repr(desc.StreamStatus?.Value)}, {shards.Count} shard(s)");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>(shard_id, record)</c> of the one record for <paramref name="key"/>, read from each shard's trim horizon.</summary>
    private static async Task<(string ShardId, Streams.Record Record)> LocateRecord(
        IAmazonDynamoDBStreams streams, string streamArn, List<Streams.Shard> shards, string key)
    {
        var cursors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var s in shards)
        {
            cursors[s.ShardId] = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
            {
                StreamArn = streamArn,
                ShardId = s.ShardId,
                ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
            })).ShardIterator;
        }

        for (var round = 0; round < 15; round++)
        {
            foreach (var shardId in cursors.Keys.ToList())
            {
                var cursor = cursors[shardId];
                if (cursor is null)
                {
                    continue;
                }

                var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursor });
                cursors[shardId] = page.NextShardIterator;
                foreach (var record in page.Records ?? [])
                {
                    if (Py.Equal(record.Dynamodb.Keys, Item(("id", S(key)))))
                    {
                        return (shardId, record);
                    }
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"no shard of {shards.Count} delivered the record for {Py.Repr(key)}");
    }

    /// <summary>The first non-empty batch an iterator yields, following it through empty batches.</summary>
    private static async Task<List<Streams.Record>> FirstRecords(IAmazonDynamoDBStreams streams, string? cursor)
    {
        for (var read = 0; read < 15; read++)
        {
            if (string.IsNullOrEmpty(cursor))
            {
                break;
            }

            var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursor });
            if (page.Records is { Count: > 0 })
            {
                return page.Records;
            }

            cursor = page.NextShardIterator;
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        return [];
    }
}
