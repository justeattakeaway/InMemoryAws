// Translated from behavioral/dynamodbstreams/check_deleted_table_stream_stays_readable_with_every_shard_closed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.RegularExpressions;
using Amazon.DynamoDBStreams;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreamChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;
using KeyType = Amazon.DynamoDBv2.KeyType;
using StreamViewType = Amazon.DynamoDBv2.StreamViewType;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbStreams;

/// <summary>dynamodbstreams.deleted-table-stream-stays-readable-with-every-shard-closed</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedTableStreamStaysReadableWithEveryShardClosed
{
    private const string Check = "deleted-table-stream-stays-readable-with-every-shard-closed";
    private const string Partition = "retained";
    private const string Label = @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}";
    private const string ShardIdForm = @"\AshardId-[0-9A-Za-z-]{20,57}\z";

    /// <summary>
    /// Deleting a table leaves its stream readable: DISABLED, every shard closed, still listed under
    /// the table's name, and the shard still serves exactly the change records written before the delete,
    /// read from TRIM_HORIZON and from AT_SEQUENCE_NUMBER at the first of them.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.deleted-table-stream-stays-readable-with-every-shard-closed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsgone-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S), new("sk", ScalarAttributeType.N)],
            KeySchema = [new("pk", KeyType.HASH), new("sk", KeyType.RANGE)],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 25));
        var streamArn = created.TableDescription.LatestStreamArn;
        var label = created.TableDescription.LatestStreamLabel;
        Ensure(Regex.IsMatch(label ?? string.Empty, $@"\A{Label}\z"), $"LatestStreamLabel {Py.Repr(label)} is not an ISO 8601 timestamp");
        Ensure(
            Regex.IsMatch(streamArn, $@"\Aarn:[^:]+:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}/stream/{Regex.Escape(label!)}\z"),
            $"LatestStreamArn is not the table's stream ARN under its label: {streamArn.Length} chars");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var shardIds = await ServingShards(streams, streamArn);

        static Dictionary<string, AttributeValue> Key(int sk) => Item(("pk", S(Partition)), ("sk", N(sk.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        await ddb.PutItemAsync(table, Item(("pk", S(Partition)), ("sk", N("1")), ("colour", S("teal"))));
        await ddb.PutItemAsync(table, Item(("pk", S(Partition)), ("sk", N("2")), ("colour", S("amber"))));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table, Key = Key(1), UpdateExpression = "SET colour = :c", ExpressionAttributeValues = Item((":c", S("plum"))),
        });
        await ddb.DeleteItemAsync(table, Key(2));
        List<(string, string)> expected = [("INSERT", "1"), ("INSERT", "2"), ("MODIFY", "1"), ("REMOVE", "2")];
        var (holder, before) = await FindPartitionRecords(streams, streamArn, shardIds, expected.Count);
        Ensure(
            before.Select(r => (r.EventName.Value, r.Dynamodb.Keys["sk"].N)).SequenceEqual(expected),
            $"while the table existed its shard held {Py.Repr(Summary(before))}, expected {Py.Repr(expected)}");
        var numbers = before.Select(r => r.Dynamodb.SequenceNumber).ToList();
        Ensure(
            numbers.All(n => Regex.IsMatch(n, @"\A\d{21,40}\z")),
            $"sequence numbers off the 21-40 digit form, lengths {Py.Repr(numbers.Select(n => n.Length).ToList())}");

        await ddb.DeleteTableAsync(table);
        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 60);
        var desc = await Poll(
            async () => (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = streamArn })).StreamDescription,
            d => d.StreamStatus?.Value == "DISABLED" && d.Shards is { Count: > 0 } && d.Shards.All(s => s.SequenceNumberRange.EndingSequenceNumber is not null),
            "the deleted table's stream to report DISABLED with every shard closed");
        Ensure(desc.TableName == table, $"the deleted table's stream names table {Py.Repr(desc.TableName)}, expected {Py.Repr(table)}");
        Ensure(
            desc.StreamViewType?.Value == "NEW_AND_OLD_IMAGES",
            $"the deleted table's stream reports view type {Py.Repr(desc.StreamViewType?.Value)}");
        Ensure(
            desc.Shards.Any(s => s.ShardId == holder),
            $"the shard that held the records is missing from the deleted table's stream: {desc.Shards.Count} shard(s) listed");
        var listed = await StreamsForTable(streams, table);
        Ensure(
            listed.SequenceEqual([streamArn]),
            $"ListStreams for the deleted table's name returned {listed.Count} ARN(s), own stream present: {Py.Repr(listed.Contains(streamArn))}");

        var oldest = await Iterator(streams, streamArn, holder, ShardIteratorType.TRIM_HORIZON);
        var (trimmed, trimEnded) = await DrainClosedShard(streams, oldest);
        Ensure(
            trimmed.Select(r => r.Dynamodb.SequenceNumber).SequenceEqual(numbers),
            $"from TRIM_HORIZON the closed shard served {Py.Repr(Summary(trimmed))}, expected the records " +
            $"written before the delete, {Py.Repr(Summary(before))}");
        Ensure(
            trimEnded,
            $"reading the closed shard from TRIM_HORIZON never reached a page without NextShardIterator; read {Py.Repr(Summary(trimmed))}");
        var cursor = await Iterator(streams, streamArn, holder, ShardIteratorType.AT_SEQUENCE_NUMBER, numbers[0]);
        var (after, ended) = await DrainClosedShard(streams, cursor);
        var own = after.Where(r => r.Dynamodb.Keys["pk"].S == Partition).ToList();
        Ensure(
            own.Select(r => r.Dynamodb.SequenceNumber).SequenceEqual(numbers),
            $"after the delete the shard served {Py.Repr(Summary(own))}, expected the same records as before it, {Py.Repr(Summary(before))}");
        Ensure(after.Count == own.Count, $"the table delete added {after.Count - own.Count} record(s) to the shard: {Py.Repr(Summary(after))}");
        Ensure(
            ended,
            "reading the closed shard of the deleted table past its records never reached a page " +
            $"without NextShardIterator; read {Py.Repr(Summary(after))}");
        var modified = own[2].Dynamodb;
        Ensure(
            Py.Equal(modified.OldImage?.GetValueOrDefault("colour"), S("teal")),
            $"the retained MODIFY record carries old image {Py.Repr(modified.OldImage)}");
        Ensure(
            Py.Equal(modified.NewImage?.GetValueOrDefault("colour"), S("plum")),
            $"the retained MODIFY record carries new image {Py.Repr(modified.NewImage)}");
        var removed = own[3].Dynamodb;
        Ensure(
            removed.NewImage is not { Count: > 0 } && Py.Equal(removed.OldImage?.GetValueOrDefault("colour"), S("amber")),
            $"the retained REMOVE record carries images {Py.Repr(new[] { removed.NewImage is not null ? "NewImage" : null, removed.OldImage is not null ? "OldImage" : null }.OfType<string>().ToList())}");
    }

    private static List<(string?, string?)> Summary(IEnumerable<Streams.Record> records) =>
        [.. records.Select(r => (r.EventName?.Value, r.Dynamodb.Keys.GetValueOrDefault("sk")?.N))];

    /// <summary>Re-read until <paramref name="done"/>(value), every 2 seconds for up to 120; fails naming <paramref name="what"/>.</summary>
    private static async Task<T> Poll<T>(Func<Task<T>> read, Func<T, bool> done, string what, double budgetSeconds = 120.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"timed out waiting for {what}; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Shard ids once the stream is ENABLED and its shards hand out iterators.</summary>
    private static async Task<List<string>> ServingShards(IAmazonDynamoDBStreams streams, string arn)
    {
        var desc = await Poll(
            async () => (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn })).StreamDescription,
            d => d.StreamStatus?.Value == "ENABLED" && d.Shards is { Count: > 0 },
            "the new stream to become ENABLED with shards");
        var shardIds = desc.Shards.Select(s => s.ShardId).ToList();
        var malformed = shardIds.Where(sid => !Regex.IsMatch(sid, ShardIdForm)).ToList();
        Ensure(malformed.Count == 0, $"{malformed.Count} shard id(s) off the shardId- form: {Py.Repr(malformed)}");
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                foreach (var sid in shardIds)
                {
                    await Iterator(streams, arn, sid, ShardIteratorType.TRIM_HORIZON);
                }

                return shardIds;
            }
            catch (Streams.ResourceNotFoundException)
            {
                // Freshly enabled shards can briefly answer not-found before they serve.
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"the stream's {shardIds.Count} shard(s) never handed out an iterator");
    }

    /// <summary><c>(shard_id, records)</c> of the shard holding this partition's records, once all arrived.</summary>
    private static async Task<(string Shard, List<Streams.Record> Records)> FindPartitionRecords(
        IAmazonDynamoDBStreams streams, string arn, List<string> shardIds, int want)
    {
        var cursors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var sid in shardIds)
        {
            cursors[sid] = await Iterator(streams, arn, sid, ShardIteratorType.TRIM_HORIZON);
        }

        var found = new Dictionary<string, List<Streams.Record>>(StringComparer.Ordinal);
        for (var round = 0; round < 12; round++)
        {
            foreach (var sid in cursors.Keys.ToList())
            {
                if (string.IsNullOrEmpty(cursors[sid]))
                {
                    continue;
                }

                var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursors[sid] });
                cursors[sid] = page.NextShardIterator;
                if (!found.TryGetValue(sid, out var records))
                {
                    found[sid] = records = [];
                }

                records.AddRange((page.Records ?? []).Where(r => r.Dynamodb.Keys["pk"].S == Partition));
            }

            if (found.FirstOrDefault(f => f.Value.Count >= want) is { Key: not null } full)
            {
                return (full.Key, full.Value);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail(
            $"the partition's {want} change records never all arrived on one shard: " +
            Py.Repr(found.Where(f => f.Value.Count > 0).ToDictionary(f => f.Key[^8..], f => Summary(f.Value), StringComparer.Ordinal)));
    }

    /// <summary><c>(records, ended)</c> reading a closed shard until a page carries no NextShardIterator.</summary>
    private static async Task<(List<Streams.Record> Records, bool Ended)> DrainClosedShard(IAmazonDynamoDBStreams streams, string? cursor)
    {
        var records = new List<Streams.Record>();
        for (var page = 0; page < 30; page++)
        {
            var answer = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursor });
            records.AddRange(answer.Records ?? []);
            cursor = answer.NextShardIterator;
            if (string.IsNullOrEmpty(cursor))
            {
                return (records, true);
            }

            if (answer.Records is not { Count: > 0 })
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        return (records, false);
    }

    /// <summary>Every stream ARN ListStreams reports under <paramref name="table"/>, following LastEvaluatedStreamArn.</summary>
    private static async Task<List<string>> StreamsForTable(IAmazonDynamoDBStreams streams, string table)
    {
        var arns = new List<string>();
        var request = new Streams.ListStreamsRequest { TableName = table };
        for (var page = 0; page < 20; page++)
        {
            var response = await streams.ListStreamsAsync(request);
            arns.AddRange((response.Streams ?? []).Select(s => s.StreamArn));
            if (string.IsNullOrEmpty(response.LastEvaluatedStreamArn))
            {
                return arns;
            }

            request.ExclusiveStartStreamArn = response.LastEvaluatedStreamArn;
        }

        throw Fail($"ListStreams for {Py.Repr(table)} never reached its last page");
    }
}
