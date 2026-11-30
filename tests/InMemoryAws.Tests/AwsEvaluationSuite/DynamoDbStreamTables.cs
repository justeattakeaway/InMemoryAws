using System.Numerics;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>_stream_table</c> and <c>_stream_records</c> helpers that the stream-image checks
/// (<c>update-item-on-an-absent-key-streams-...</c>, <c>put-item-replacing-an-item-streams-...</c>) share.
/// </summary>
public static class DynamoDbStreamTables
{
    /// <summary>Stream records for a fresh table are polled to the condition within this deadline.</summary>
    public const double DeliveryDeadlineSeconds = 240;

    /// <summary>The checks' <c>_stream_table</c>: a PAY_PER_REQUEST table keyed by <c>id</c> with a stream of the given view type, ACTIVE.</summary>
    public static async Task<(string Name, string Stream)> StreamTable(FidelityContext ctx, IAmazonDynamoDB ddb, StreamViewType view, string check)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ddb);
        var name = FidelityContext.UniqueName("sim2real-ddbstrm-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = view },
            Tags = [new Tag { Key = "sim2real", Value = check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.DeleteTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 250);
        var desc = (await ddb.DescribeTableAsync(name)).Table;
        return (name, desc.LatestStreamArn);
    }

    /// <summary>The checks' <c>_stream_records</c>: every record on the stream from TRIM_HORIZON, polled until at least <paramref name="want"/> have arrived.</summary>
    public static async Task<List<Streams.Record>> StreamRecords(FidelityContext ctx, string streamArn, int want)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var st = ctx.DynamoStreams;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(DeliveryDeadlineSeconds);
        while (true)
        {
            var shards = new List<Streams.Shard>();
            var request = new Streams.DescribeStreamRequest { StreamArn = streamArn };
            while (true)
            {
                var desc = (await st.DescribeStreamAsync(request)).StreamDescription;
                shards.AddRange(desc.Shards ?? []);
                if (string.IsNullOrEmpty(desc.LastEvaluatedShardId))
                {
                    break;
                }

                request.ExclusiveStartShardId = desc.LastEvaluatedShardId;
            }

            var records = new List<Streams.Record>();
            foreach (var shard in shards)
            {
                var it = (await st.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
                {
                    StreamArn = streamArn,
                    ShardId = shard.ShardId,
                    ShardIteratorType = Amazon.DynamoDBStreams.ShardIteratorType.TRIM_HORIZON,
                })).ShardIterator;
                for (var i = 0; i < 20; i++)
                {
                    var page = await st.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = it });
                    records.AddRange(page.Records ?? []);
                    it = page.NextShardIterator;
                    if (string.IsNullOrEmpty(it) || page.Records is not { Count: > 0 })
                    {
                        break;
                    }
                }
            }

            if (records.Count >= want)
            {
                return [.. records.OrderBy(r => BigInteger.Parse(r.Dynamodb.SequenceNumber, CultureInfo.InvariantCulture))];
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"{records.Count} of {want} records on the stream after {DeliveryDeadlineSeconds}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }
}
