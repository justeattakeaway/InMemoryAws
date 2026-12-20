using Amazon.DynamoDBStreams;
using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the iterator checks repeat in their own helpers: waiting for a stream's shards to serve,
/// following an iterator chain, and dropping a table once its stream has settled.
/// </summary>
public static class DynamoDbStreamChecks
{
    /// <summary>
    /// The checks' <c>_ready_shards</c>: shard ids once the stream is ENABLED and every shard hands out
    /// a TRIM_HORIZON iterator, every 2 seconds for up to <paramref name="budgetSeconds"/>.
    /// </summary>
    public static async Task<List<string>> ReadyShards(IAmazonDynamoDBStreams streams, string arn, double budgetSeconds)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn })).StreamDescription;
            var ids = (desc.Shards ?? []).Select(s => s.ShardId).ToList();
            object seen = (desc.StreamStatus?.Value, ids.Count);
            if (desc.StreamStatus?.Value == "ENABLED" && ids.Count > 0)
            {
                try
                {
                    foreach (var sid in ids)
                    {
                        await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
                        {
                            StreamArn = arn, ShardId = sid, ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
                        });
                    }

                    return ids;
                }
                catch (Streams.ResourceNotFoundException)
                {
                    seen = (desc.StreamStatus?.Value, "shard not yet readable");
                }
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"stream never became readable in {budgetSeconds:0.0}s; last saw {Py.Repr(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The iterator a GetShardIterator call hands out.</summary>
    public static async Task<string> Iterator(
        IAmazonDynamoDBStreams streams, string arn, string shard, ShardIteratorType type, string? sequenceNumber = null, DateTime? timestamp = null)
    {
        ArgumentNullException.ThrowIfNull(streams);
        return (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = arn,
            ShardId = shard,
            ShardIteratorType = type,
            SequenceNumber = sequenceNumber,
            Timestamp = timestamp,
        })).ShardIterator;
    }

    /// <summary>
    /// The checks' <c>_follow</c>: chain GetRecords from <paramref name="iterator"/> until
    /// <paramref name="want"/> records arrived, the shard ends, or <paramref name="budgetSeconds"/> pass.
    /// </summary>
    public static async Task<List<Streams.Record>> Follow(IAmazonDynamoDBStreams streams, string? iterator, int want, double budgetSeconds)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var got = new List<Streams.Record>();
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (!string.IsNullOrEmpty(iterator) && got.Count < want)
        {
            var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = iterator });
            got.AddRange(page.Records ?? []);
            iterator = page.NextShardIterator;
            if (got.Count >= want || string.IsNullOrEmpty(iterator) || FidelityTime.UtcNow > deadline)
            {
                break;
            }

            if (page.Records is not { Count: > 0 })
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        return got;
    }

    /// <summary>
    /// The checks' <c>_first_record</c> / <c>_next_record</c>: the first record the iterator chain
    /// yields within <paramref name="budgetSeconds"/>, and the iterator after its page.
    /// </summary>
    public static async Task<(Streams.Record? Record, string? Next)> NextRecord(IAmazonDynamoDBStreams streams, string? iterator, double budgetSeconds)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (!string.IsNullOrEmpty(iterator))
        {
            var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = iterator });
            iterator = page.NextShardIterator;
            if (page.Records is { Count: > 0 })
            {
                return (page.Records[0], iterator);
            }

            if (FidelityTime.UtcNow > deadline)
            {
                return (null, iterator);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        return (null, null);
    }

    /// <summary>
    /// The checks' <c>_drop_table_when_settled</c>: delete the table once its stream is not
    /// mid-transition (up to 8 looks, 2 seconds apart), then wait until the table is gone.
    /// </summary>
    public static Func<Task> DropTableWhenSettled(IAmazonDynamoDB ddb, IAmazonDynamoDBStreams streams, string table, string arn) => async () =>
    {
        for (var look = 0; look < 8; look++)
        {
            var (described, error) = await FidelityContext.Capture(() => streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn }));
            if (error is not null)
            {
                if (error.Code != "ResourceNotFoundException")
                {
                    throw error.Exception;
                }

                break;
            }

            if (described!.StreamDescription.StreamStatus?.Value is "ENABLED" or "DISABLED")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        try
        {
            await ddb.DeleteTableAsync(table);
        }
        catch (Amazon.DynamoDBv2.Model.ResourceNotFoundException)
        {
            return;
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 20);
    };
}
