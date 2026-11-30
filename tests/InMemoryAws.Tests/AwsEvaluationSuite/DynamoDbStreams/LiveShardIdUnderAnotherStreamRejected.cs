// Translated from behavioral/dynamodbstreams/check_live_shard_id_under_another_stream_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBStreams;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;
using KeyType = Amazon.DynamoDBv2.KeyType;
using StreamViewType = Amazon.DynamoDBv2.StreamViewType;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.live-shard-id-under-another-stream-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LiveShardIdUnderAnotherStreamRejected
{
    private const string Check = "live-shard-id-under-another-stream-rejected";

    /// <summary>
    /// A shard id is scoped to its stream: a live shard of one table's stream, named under a second
    /// table's stream ARN, is refused as a missing shard, while under its own stream it reads its record.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_streams_GetShardIterator.html
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.live-shard-id-under-another-stream-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var (ownerTable, ownerArn) = await StreamTable(ctx, ddb, "sim2real-behav-dbsown-");
        var (otherTable, otherArn) = await StreamTable(ctx, ddb, "sim2real-behav-dbsoth-");
        var ownerShards = await ServingShards(ddb, streams, ownerTable, ownerArn);
        var otherShards = await ServingShards(ddb, streams, otherTable, otherArn);
        await ddb.PutItemAsync(new PutItemRequest { TableName = ownerTable, Item = Item(("id", S("scoped")), ("v", N("3"))) });
        var holder = await ShardHolding(streams, ownerArn, ownerShards, "scoped");
        var otherIds = otherShards.Select(s => s.ShardId).ToHashSet(StringComparer.Ordinal);
        Ensure(!otherIds.Contains(holder), $"the second stream already lists the first stream's shard {Py.Repr(holder)}");

        Task<Streams.GetShardIteratorResponse> Borrowed() => streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = otherArn,
            ShardId = holder,
            ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
        });

        var got = await Refusal(Borrowed);
        Ensure(got == ("ResourceNotFoundException", "Requested resource not found: Shard does not exist"),
            $"a live shard id under another stream's ARN answered {Py.Repr(got)}");

        // Effect absent: the refused request did not attach the shard to the second stream.
        var listed = await AllShardIds(streams, otherArn);
        Ensure(!listed.Contains(holder),
            $"after the refusal the second stream lists the borrowed shard; shards {Py.Repr(DynamoDbItemChecks.Sorted(listed))}");
        Ensure(listed.SetEquals(otherIds),
            $"the second stream's shard set changed from {Py.Repr(DynamoDbItemChecks.Sorted(otherIds))} "
            + $"to {Py.Repr(DynamoDbItemChecks.Sorted(listed))}");

        // The same shard id under its own stream ARN reads the record written to it.
        var own = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = ownerArn,
            ShardId = holder,
            ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
        })).ShardIterator;
        var records = await ReadUntilFound(streams, own);
        var keys = records.Select(r => r.Dynamodb.Keys).ToList();
        Ensure(Py.Equal(keys, new[] { Item(("id", S("scoped"))) }), $"the shard under its own stream read keys {Py.Repr(keys)}");
        Ensure(Py.Equal(records[0].Dynamodb.NewImage["v"], N("3")),
            $"the shard under its own stream read image {Py.Repr(records[0].Dynamodb.NewImage)}");

        // And the identical refused request is still refused: the refusal is a fact, not a race.
        var again = await Refusal(Borrowed);
        Ensure(again == got, $"repeating the borrowed-shard request answered {Py.Repr(again)}, then {Py.Repr(got)}");
    }

    /// <summary>A fresh on-demand table with a NEW_IMAGE stream, deleted (and waited gone) at cleanup.</summary>
    private static async Task<(string Name, string StreamArn)> StreamTable(FidelityContext ctx, IAmazonDynamoDB ddb, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var made = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("id", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 12));
        return (name, made.TableDescription.LatestStreamArn);
    }

    /// <summary>The stream's shards once the table is ACTIVE and its first shard issues an iterator.</summary>
    private static async Task<List<Streams.Shard>> ServingShards(IAmazonDynamoDB ddb, IAmazonDynamoDBStreams streams, string table, string streamArn)
    {
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = streamArn })).StreamDescription;
            var shards = desc.Shards ?? [];
            if (desc.StreamStatus?.Value == "ENABLED" && shards.Count > 0)
            {
                // Shards of a just-enabled stream can be listed a moment before they serve.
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

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"the stream of {table} never served its shards");
    }

    /// <summary>The id of the shard whose records carry <paramref name="key"/>, read from each trim horizon.</summary>
    private static async Task<string> ShardHolding(IAmazonDynamoDBStreams streams, string streamArn, List<Streams.Shard> shards, string key)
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
            foreach (var (shardId, cursor) in cursors.ToList())
            {
                if (string.IsNullOrEmpty(cursor))
                {
                    continue;
                }

                var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursor });
                cursors[shardId] = page.NextShardIterator;
                if ((page.Records ?? []).Any(r => Py.Equal(r.Dynamodb.Keys, Item(("id", S(key))))))
                {
                    return shardId;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"none of {shards.Count} shard(s) delivered the record for {Py.Repr(key)}");
    }

    /// <summary>The first batch holding records, following the iterator through empty batches.</summary>
    private static async Task<List<Streams.Record>> ReadUntilFound(IAmazonDynamoDBStreams streams, string? cursor)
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

    private static async Task<HashSet<string>> AllShardIds(IAmazonDynamoDBStreams streams, string streamArn)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string? start = null;
        while (true)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = streamArn, ExclusiveStartShardId = start })).StreamDescription;
            ids.UnionWith((desc.Shards ?? []).Select(s => s.ShardId));
            start = desc.LastEvaluatedShardId;
            if (string.IsNullOrEmpty(start))
            {
                return ids;
            }
        }
    }

    /// <summary><c>(code, message)</c> of the refused call; an accepted call raises with what came back.</summary>
    private static Task<(string? Code, string? Message)> Refusal<T>(Func<Task<T>> call)
        where T : class =>
        DynamoDbTableChecks.RefusalOf(call, answer => $"expected a refusal, the call succeeded: {answer}");
}
