using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using Streams = Amazon.DynamoDBStreams.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the v1.0.5 table checks repeat in their own helpers: waits cut to what the runner's budget
/// leaves, a streamed table and the reader of its records, and BatchWriteItem requests as boto3
/// shows them.
/// </summary>
public static class DynamoDbBoundedWaits
{
    /// <summary><c>max(floor, min(want, ctx.time_left() - reserve))</c>.</summary>
    public static double Cap(FidelityContext ctx, double want, double reserve, double floor)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(floor, Math.Min(want, ctx.TimeLeftSeconds - reserve));
    }

    /// <summary>
    /// <paramref name="read"/> every <paramref name="intervalSeconds"/> until <paramref name="done"/>
    /// holds, failing with <paramref name="timedOut"/>(last value) once <paramref name="capSeconds"/> have passed.
    /// </summary>
    public static async Task<T> Until<T>(
        Func<Task<T>> read, Func<T, bool> done, double capSeconds, Func<T, string> timedOut, double intervalSeconds = 2.0)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(timedOut);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(capSeconds);
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(timedOut(value));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    /// <summary>
    /// The multi-attribute index checks' <c>_until(ctx, read, done, what)</c>: re-read every second for
    /// up to 90 seconds, or what the check has left less a minute, but at least 5.
    /// </summary>
    public static Task<T> UntilIndexed<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        var left = Cap(ctx, 90.0, 60.0, 5.0);
        return Until(read, done, left, value => $"{what} did not hold within {left:0}s; last read {Py.Repr(value)}", intervalSeconds: 1);
    }

    /// <summary>
    /// The stream checks' <c>_deadline</c> (<c>_until</c>, <c>_give_up_at</c>), as the seconds from now:
    /// what the runner leaves less a minute for cleanup, at least 20.
    /// </summary>
    public static double StreamWaitSeconds(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(20.0, ctx.TimeLeftSeconds - 60.0);
    }

    /// <summary>
    /// The checks' <c>_streamed_table</c>: an on-demand table keyed on the string
    /// <paramref name="keyName"/> streaming NEW_AND_OLD_IMAGES; its name and stream ARN once ACTIVE.
    /// </summary>
    public static async Task<(string Name, string StreamArn)> StreamedTable(
        FidelityContext ctx, IAmazonDynamoDB ddb, string prefix, string keyName, string check, Func<string?, string> timedOut)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(timedOut);
        var name = FidelityContext.UniqueName(prefix);
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            KeySchema = [new KeySchemaElement(keyName, KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition(keyName, ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_AND_OLD_IMAGES },
            Tags = [new Tag { Key = "sim2real", Value = check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTablePolling(ddb, name, seconds: 180));
        var table = await Until(
            async () => (await ddb.DescribeTableAsync(name)).Table,
            t => t.TableStatus?.Value == "ACTIVE" && !string.IsNullOrEmpty(t.LatestStreamArn),
            StreamWaitSeconds(ctx),
            t => timedOut(t.TableStatus?.Value));
        return (name, table.LatestStreamArn);
    }

    /// <summary>
    /// The checks' <c>_read_stream</c> / <c>_collect</c>: every record on every shard from the trim
    /// horizon, a round a second, until <paramref name="ready"/>(records); fails with
    /// <paramref name="failure"/> followed by the event names and keys read.
    /// </summary>
    public static Task<List<Streams.Record>> ReadStream(
        DynamoDbStreamShardReader reader, Func<List<Streams.Record>, bool> ready, double capSeconds, string failure)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var records = new List<Streams.Record>();
        return Until(
            async () =>
            {
                records.AddRange(await reader.Pull());
                return records;
            },
            ready,
            capSeconds,
            seen => $"{failure}{DynamoDbStreamShardReader.Summary(seen)}",
            intervalSeconds: 1);
    }

    /// <summary><c>[(r["eventName"], r["dynamodb"].get("NewImage")) for r in records]</c>.</summary>
    public static List<(string? EventName, Dictionary<string, Streams.AttributeValue>? NewImage)> NamesAndNewImages(IEnumerable<Streams.Record> records) =>
        [.. records.Select(r => (r.EventName?.Value, r.Dynamodb.NewImage))];

    /// <summary>BatchWriteItem's table-to-requests map as boto3 shows it; <see langword="null"/> stays <c>None</c>.</summary>
    public static Dictionary<string, object?>? BotoRequestItems(Dictionary<string, List<WriteRequest>>? requestItems) =>
        requestItems?.ToDictionary(e => e.Key, e => (object?)e.Value.Select(BotoWriteRequest).ToList(), StringComparer.Ordinal);

    /// <summary>A write request as boto3 shows it: <c>{"PutRequest": {"Item": ...}}</c> or <c>{"DeleteRequest": {"Key": ...}}</c>.</summary>
    public static Dictionary<string, object?> BotoWriteRequest(WriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (request.PutRequest is { } put)
        {
            result["PutRequest"] = new Dictionary<string, object?> { ["Item"] = put.Item };
        }

        if (request.DeleteRequest is { } delete)
        {
            result["DeleteRequest"] = new Dictionary<string, object?> { ["Key"] = delete.Key };
        }

        return result;
    }

    /// <summary><c>{**item, name: value}</c>.</summary>
    public static Dictionary<string, AttributeValue> With(
        this Dictionary<string, AttributeValue> item, params (string Name, AttributeValue Value)[] entries)
    {
        ArgumentNullException.ThrowIfNull(item);
        var copy = new Dictionary<string, AttributeValue>(item, StringComparer.Ordinal);
        foreach (var (name, value) in Item(entries))
        {
            copy[name] = value;
        }

        return copy;
    }

    /// <summary><c>threading.Barrier</c>: every participant waits until all have arrived.</summary>
    public sealed class StartLine(int participants)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        public Task Wait(CancellationToken cancellationToken)
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _all.TrySetResult();
            }

            return _all.Task.WaitAsync(cancellationToken);
        }
    }
}
