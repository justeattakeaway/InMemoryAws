// Translated from behavioral/dynamodbstreams/check_sequence_number_with_positional_iterator_type_rejected.py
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

/// <summary>dynamodbstreams.sequence-number-with-positional-iterator-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SequenceNumberWithPositionalIteratorTypeRejected
{
    private const string Check = "sequence-number-with-positional-iterator-type-rejected";
    private const string Refused =
        "One or more parameter values were invalid: " +
        "SequenceNumber should not be passed for this iterator type";

    /// <summary>
    /// GetShardIterator refuses a SequenceNumber beside TRIM_HORIZON or LATEST, while each type
    /// without one positions as documented and AT_SEQUENCE_NUMBER accepts the same number.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.sequence-number-with-positional-iterator-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsseqpos-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.KEYS_ONLY },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 25));
        var streamArn = created.TableDescription.LatestStreamArn;
        var label = created.TableDescription.LatestStreamLabel;
        Ensure(
            Regex.IsMatch(label ?? string.Empty, @"\A\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}\z"),
            $"LatestStreamLabel {Py.Repr(label)} is not an ISO 8601 timestamp");
        Ensure(
            Regex.IsMatch(streamArn, $@"\Aarn:[^:]+:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(table)}/stream/{Regex.Escape(label!)}\z"),
            $"LatestStreamArn does not name this table's stream under its label: {streamArn.Length} chars");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var shardIds = await ReadyShards(streams, streamArn, 120);
        var firstKey = Item(("pk", S("earliest")));
        await ddb.PutItemAsync(table, firstKey);
        var (shard, first) = await RecordFor(streams, streamArn, shardIds, firstKey);
        var sequence = first.Dynamodb.SequenceNumber;
        Ensure(Regex.IsMatch(shard, @"\AshardId-[0-9A-Za-z-]{20,57}\z"), $"the record's shard id {Py.Repr(shard)} is off the shardId- form");
        Ensure(Regex.IsMatch(sequence, @"\A\d{21,40}\z"), $"the record's SequenceNumber is not a 21-40 digit string: {sequence.Length} chars");

        foreach (var kind in new[] { ShardIteratorType.TRIM_HORIZON, ShardIteratorType.LATEST })
        {
            var error = await FidelityContext.CaptureError(() => streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
            {
                StreamArn = streamArn, ShardId = shard, ShardIteratorType = kind, SequenceNumber = sequence,
            }));
            Ensure(error is not null, "expected a refusal, the call succeeded: ['ShardIterator']");
            Ensure(error!.Code == "ValidationException", $"{kind} with a SequenceNumber must be refused with ValidationException, got {Py.Repr(error.Code)}");
            Ensure(error.Message == Refused, $"{kind} with a SequenceNumber answered message {Py.Repr(error.Message)}");
        }

        // The legal neighbours: the same requests without the number, and the number with AT_.
        var atSeq = await Iterator(streams, streamArn, shard, ShardIteratorType.AT_SEQUENCE_NUMBER, sequence);
        var head = (await FirstBatch(streams, atSeq)).Select(r => r.Dynamodb.SequenceNumber).Take(1).ToList();
        Ensure(head.SequenceEqual([sequence]), $"AT_SEQUENCE_NUMBER at the record's own number began at {Py.Repr(head)}");
        var trim = await Iterator(streams, streamArn, shard, ShardIteratorType.TRIM_HORIZON);
        var oldest = (await FirstBatch(streams, trim)).Select(r => r.Dynamodb.Keys).Take(1).ToList();
        Ensure(
            oldest.Count == 1 && Py.Equal(oldest[0], firstKey),
            $"TRIM_HORIZON without a SequenceNumber began at {Py.Repr(oldest)}");
        var latest = await Iterator(streams, streamArn, shard, ShardIteratorType.LATEST);
        var now = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = latest });
        Ensure(
            (now.Records ?? []).Count == 0,
            $"LATEST read records written before it was issued: {Py.Repr(now.Records?.Select(r => r.Dynamodb.Keys).ToList())}");
        Ensure(!string.IsNullOrEmpty(now.NextShardIterator), "LATEST on an open shard returned no NextShardIterator");

        // Effect absent: the refused requests issued no iterator, so the shard is unchanged and open.
        var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = streamArn })).StreamDescription;
        var entry = (desc.Shards ?? []).FirstOrDefault(s => s.ShardId == shard);
        Ensure(entry is not null, $"the record's shard vanished from {(desc.Shards ?? []).Count} shard(s)");
        Ensure(
            entry!.SequenceNumberRange.EndingSequenceNumber is null,
            $"the refused requests closed the shard: range {Py.Repr(entry.SequenceNumberRange)}");
    }

    /// <summary><c>(shard_id, record)</c> of the change record for <paramref name="key"/>, read from each trim horizon.</summary>
    private static async Task<(string Shard, Streams.Record Record)> RecordFor(
        IAmazonDynamoDBStreams streams, string arn, List<string> shardIds, Dictionary<string, AttributeValue> key)
    {
        var cursors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var sid in shardIds)
        {
            cursors[sid] = await Iterator(streams, arn, sid, ShardIteratorType.TRIM_HORIZON);
        }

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
                foreach (var record in page.Records ?? [])
                {
                    if (Py.Equal(record.Dynamodb.Keys, key))
                    {
                        return (sid, record);
                    }
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"no shard of {shardIds.Count} delivered the record for {Py.Repr(key)}");
    }

    /// <summary>The first non-empty page an iterator yields, following it through empty pages.</summary>
    private static async Task<List<Streams.Record>> FirstBatch(IAmazonDynamoDBStreams streams, string? cursor)
    {
        for (var read = 0; read < 12; read++)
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
