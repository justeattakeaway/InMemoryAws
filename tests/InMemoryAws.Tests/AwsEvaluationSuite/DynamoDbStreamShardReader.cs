using Amazon.DynamoDBStreams;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The capture checks' <c>_ShardReader</c> (and its inlined twins, <c>_collect</c> and
/// <c>_read_open_stream</c>): reads every shard of one stream from TRIM_HORIZON, picking up shards
/// that appear later, one GetRecords per live iterator a round.
/// </summary>
public sealed class DynamoDbStreamShardReader(IAmazonDynamoDBStreams streams, string arn)
{
    private readonly Dictionary<string, string?> _cursor = new(StringComparer.Ordinal);

    /// <summary>Every shard id of the stream, following <c>LastEvaluatedShardId</c>.</summary>
    public static async Task<List<string>> ShardIds(IAmazonDynamoDBStreams streams, string arn)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var ids = new List<string>();
        string? start = null;
        while (true)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn, ExclusiveStartShardId = start })).StreamDescription;
            ids.AddRange((desc.Shards ?? []).Select(s => s.ShardId));
            start = desc.LastEvaluatedShardId;
            if (string.IsNullOrEmpty(start))
            {
                return ids;
            }
        }
    }

    /// <summary>The stream's status, as DescribeStream reports it.</summary>
    public static async Task<string?> Status(IAmazonDynamoDBStreams streams, string arn)
    {
        ArgumentNullException.ThrowIfNull(streams);
        return (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn })).StreamDescription.StreamStatus?.Value;
    }

    /// <summary>
    /// <c>ready(budget_s)</c>: wait until the stream is ENABLED and each of its shards hands out an
    /// iterator (an ENABLED stream can briefly refuse one), every 2 seconds; fails with
    /// <paramref name="timedOut"/> when given.
    /// </summary>
    public async Task Ready(double budgetSeconds, string? timedOut = null)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var status = await Status(streams, arn);
            var ids = status == "ENABLED" ? await ShardIds(streams, arn) : [];
            if (ids.Count > 0)
            {
                try
                {
                    foreach (var sid in ids)
                    {
                        await Open(sid);
                    }

                    return;
                }
                catch (Amazon.DynamoDBStreams.Model.ResourceNotFoundException)
                {
                }
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(timedOut ?? $"stream never became readable within {budgetSeconds:0}s; last status {Py.Repr(status)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>pull()</c>: one GetRecords per live iterator; the records read, in shard order.</summary>
    public async Task<List<Streams.Record>> Pull()
    {
        foreach (var sid in await ShardIds(streams, arn))
        {
            await Open(sid);
        }

        var got = new List<Streams.Record>();
        foreach (var (sid, it) in _cursor.ToList())
        {
            if (it is null)
            {
                continue;
            }

            var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = it });
            got.AddRange(page.Records ?? []);
            _cursor[sid] = page.NextShardIterator;
        }

        return got;
    }

    /// <summary>
    /// <c>until(done, budget_s)</c>: every record read, a round a second, until
    /// <paramref name="done"/>(records so far) holds; fails naming what was read.
    /// </summary>
    public async Task<List<Streams.Record>> Until(Func<List<Streams.Record>, bool> done, double budgetSeconds, string failure = "stream did not reach the expected records in")
    {
        ArgumentNullException.ThrowIfNull(done);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        var seen = new List<Streams.Record>();
        while (true)
        {
            seen.AddRange(await Pull());
            if (done(seen))
            {
                return seen;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{failure} {budgetSeconds:0}s; read {Summary(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary><c>[(r["eventName"], r["dynamodb"].get("Keys")) for r in records]</c>, as Python prints it.</summary>
    public static string Summary(IEnumerable<Streams.Record> records) =>
        Py.Repr(records.Select(r => (r.EventName?.Value, r.Dynamodb.Keys)).ToList());

    /// <summary><c>[r for r in records if r["dynamodb"].get("Keys") == key]</c>.</summary>
    public static List<Streams.Record> ForKey(IEnumerable<Streams.Record> records, object key) =>
        [.. records.Where(r => Py.Equal(r.Dynamodb.Keys, key))];

    private async Task Open(string sid)
    {
        if (!_cursor.ContainsKey(sid))
        {
            _cursor[sid] = (await streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
            {
                StreamArn = arn,
                ShardId = sid,
                ShardIteratorType = ShardIteratorType.TRIM_HORIZON,
            })).ShardIterator;
        }
    }
}
