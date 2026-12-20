// Translated from behavioral/dynamodbstreams/check_at_timestamp_before_trim_horizon_reads_from_oldest_record.py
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

/// <summary>dynamodbstreams.at-timestamp-before-trim-horizon-reads-from-oldest-record</summary>
[Category("AwsEvaluationSuite")]
public sealed class AtTimestampBeforeTrimHorizonReadsFromOldestRecord
{
    private const string Check = "at-timestamp-before-trim-horizon-reads-from-oldest-record";
    private static readonly string[] Versions = ["alpha", "beta", "gamma"];

    /// <summary>
    /// An AT_TIMESTAMP iterator whose timestamp predates the stream's trim horizon starts at the
    /// oldest record, so it reads the very records a TRIM_HORIZON iterator on that shard reads.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.at-timestamp-before-trim-horizon-reads-from-oldest-record")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        const double Budget = 180.0;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsattime-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("doc", KeyType.HASH)],
            AttributeDefinitions = [new("doc", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var streamArn = created.TableDescription.LatestStreamArn;
        ctx.OnCleanup(DropTableWhenSettled(ddb, streams, table, streamArn));
        Ensure(
            Regex.IsMatch(streamArn ?? string.Empty, $@"\Aarn:[^:]+:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}/stream/\S+\z"),
            $"LatestStreamArn has an unexpected form: {Py.Repr(streamArn)}");
        var shardIds = await ReadyShards(streams, streamArn!, Budget);
        foreach (var version in Versions)
        {
            await ddb.PutItemAsync(table, Item(("doc", S("revisioned-note")), ("rev", S(version))));
        }

        var horizon = new Dictionary<string, List<Streams.Record>>(StringComparer.Ordinal);
        for (var round = 0; round < 5; round++)
        {
            if (horizon.Values.Sum(v => v.Count) >= Versions.Length)
            {
                break;
            }

            foreach (var sid in shardIds)
            {
                var it = await Iterator(streams, streamArn!, sid, ShardIteratorType.TRIM_HORIZON);
                horizon[sid] = await Follow(streams, it, Versions.Length, 4.0);
            }
        }

        var holding = horizon.Where(h => h.Value.Count > 0).ToList();
        Ensure(
            holding.Count == 1,
            $"the {Versions.Length} writes to one key must sit on exactly one shard; per-shard counts " +
            $"were {{{string.Join(", ", horizon.Select(h => $"{h.Key[^8..]}: {h.Value.Count}"))}}}");
        var (shard, fromHorizon) = (holding[0].Key, holding[0].Value);
        var revs = fromHorizon.Select(r => r.Dynamodb.NewImage["rev"].S).ToList();
        Ensure(revs.SequenceEqual(Versions), $"TRIM_HORIZON read {Py.Repr(revs)}, expected {Py.Repr(Versions.ToList())}");

        // A day before the stream existed is older than any trim horizon this stream can have.
        var longAgo = (FidelityTime.UtcNow - TimeSpan.FromDays(1)).UtcDateTime;
        var oldIter = await Iterator(streams, streamArn!, shard, ShardIteratorType.AT_TIMESTAMP, timestamp: longAgo);
        Ensure(
            oldIter is { Length: >= 1 and <= 2048 },
            $"AT_TIMESTAMP must mint an iterator of 1-2048 characters, got length {Py.Repr(oldIter?.Length)}");
        var fromOld = await Follow(streams, oldIter, Versions.Length, Budget);
        var oldRevs = fromOld.Select(r => r.Dynamodb.NewImage["rev"].S).ToList();
        Ensure(
            oldRevs.SequenceEqual(Versions),
            "an AT_TIMESTAMP iterator older than the trim horizon must start at the oldest record " +
            $"and read every revision in order; expected {Py.Repr(Versions.ToList())}, got {Py.Repr(oldRevs)}");
        var wantSeqs = fromHorizon.Select(r => r.Dynamodb.SequenceNumber).ToList();
        var gotSeqs = fromOld.Select(r => r.Dynamodb.SequenceNumber).ToList();
        Ensure(
            gotSeqs.SequenceEqual(wantSeqs),
            "the AT_TIMESTAMP read must return the same records as TRIM_HORIZON; sequence numbers " +
            $"{Py.Repr(gotSeqs)} against {Py.Repr(wantSeqs)}");
    }
}
