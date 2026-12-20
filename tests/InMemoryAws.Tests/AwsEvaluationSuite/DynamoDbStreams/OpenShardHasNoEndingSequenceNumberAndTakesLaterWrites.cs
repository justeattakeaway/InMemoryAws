// Translated from behavioral/dynamodbstreams/check_open_shard_has_no_ending_sequence_number_and_takes_later_writes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Numerics;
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

/// <summary>dynamodbstreams.open-shard-has-no-ending-sequence-number-and-takes-later-writes</summary>
[Category("AwsEvaluationSuite")]
public sealed class OpenShardHasNoEndingSequenceNumberAndTakesLaterWrites
{
    private const string Check = "open-shard-has-no-ending-sequence-number-and-takes-later-writes";

    /// <summary>
    /// A shard whose SequenceNumberRange has a StartingSequenceNumber and no EndingSequenceNumber
    /// is open: an iterator parked after its last record later yields a new write from that shard.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.open-shard-has-no-ending-sequence-number-and-takes-later-writes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        const double Budget = 150.0;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsopen-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("sensor", KeyType.HASH)],
            AttributeDefinitions = [new("sensor", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.NEW_IMAGE },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var streamArn = created.TableDescription.LatestStreamArn;
        ctx.OnCleanup(DropTableWhenSettled(ddb, streams, table, streamArn));
        Ensure(
            streamArn is not null && streamArn.Contains($":table/{table}/stream/", StringComparison.Ordinal),
            $"CreateTable must return the new stream's ARN under the table, got {Py.Repr(streamArn)}");
        var shardIds = await ReadyShards(streams, streamArn!, Budget);
        await ddb.PutItemAsync(table, Item(("sensor", S("thermometer-7")), ("reading", N("18"))));

        Streams.Record? first = null;
        string? shard = null;
        for (var round = 0; round < 4 && first is null; round++)
        {
            foreach (var sid in shardIds)
            {
                var it = await Iterator(streams, streamArn!, sid, ShardIteratorType.TRIM_HORIZON);
                var (rec, _) = await NextRecord(streams, it, 4.0);
                if (rec is not null)
                {
                    (first, shard) = (rec, sid);
                    break;
                }
            }
        }

        Ensure(first is not null, $"the first write reached none of the {shardIds.Count} shards");
        var firstSeq = first!.Dynamodb.SequenceNumber;
        Ensure(Py.Equal(first.Dynamodb.NewImage["reading"], N("18")), Py.Repr(first.Dynamodb));
        var before = await Ranges(streams, streamArn!);
        Ensure(before.ContainsKey(shard!), "DescribeStream no longer lists the shard that took the write");
        var range = before[shard!];
        Ensure(
            range.EndingSequenceNumber is null,
            $"a shard still taking writes must have no EndingSequenceNumber; its range is {Py.Repr(range)}");
        var start = range.StartingSequenceNumber ?? string.Empty;
        Ensure(
            start.Length > 0 && start.All(char.IsAsciiDigit) && Big(start) <= Big(firstSeq),
            $"the open shard's StartingSequenceNumber {Py.Repr(start)} must be a number at or below its first record's {Py.Repr(firstSeq)}");

        // An iterator parked after the only record; an open shard must still serve what comes next.
        var parked = await Iterator(streams, streamArn!, shard!, ShardIteratorType.AFTER_SEQUENCE_NUMBER, firstSeq);
        await ddb.PutItemAsync(table, Item(("sensor", S("thermometer-7")), ("reading", N("21"))));
        var (second, _) = await NextRecord(streams, parked, Budget);
        Ensure(
            second is not null,
            $"an iterator parked after the last record of an OPEN shard yielded nothing for {Budget:0}s after a second write to the same key");
        Ensure(
            Py.Equal(second!.Dynamodb.NewImage["reading"], N("21")),
            $"the record after the parked position must be the second write, got {Py.Repr(second.Dynamodb.NewImage)}");
        Ensure(second.EventName?.Value == "MODIFY", $"second write recorded as {Py.Repr(second.EventName?.Value)}");
        Ensure(
            Big(second.Dynamodb.SequenceNumber) > Big(firstSeq),
            "a later record on an open shard must carry a higher sequence number; " +
            $"{Py.Repr(second.Dynamodb.SequenceNumber)} is not above {Py.Repr(firstSeq)}");
        var after = await Ranges(streams, streamArn!);
        var afterStart = after.GetValueOrDefault(shard!)?.StartingSequenceNumber;
        Ensure(afterStart == start, $"the shard's StartingSequenceNumber moved from {Py.Repr(start)} to {Py.Repr(afterStart)}");
        Ensure(
            after.TryGetValue(shard!, out var later) && later.EndingSequenceNumber is null,
            "the shard is still open after taking the second write, so it must still have no " +
            $"EndingSequenceNumber; its range is {Py.Repr(after.GetValueOrDefault(shard!))}");
    }

    private static BigInteger Big(string digits) => BigInteger.Parse(digits, CultureInfo.InvariantCulture);

    /// <summary>ShardId to SequenceNumberRange, over every DescribeStream page.</summary>
    private static async Task<Dictionary<string, Streams.SequenceNumberRange>> Ranges(IAmazonDynamoDBStreams streams, string arn)
    {
        var output = new Dictionary<string, Streams.SequenceNumberRange>(StringComparer.Ordinal);
        string? start = null;
        for (var page = 0; page < 20; page++)
        {
            var desc = (await streams.DescribeStreamAsync(new Streams.DescribeStreamRequest { StreamArn = arn, ExclusiveStartShardId = start })).StreamDescription;
            foreach (var s in desc.Shards ?? [])
            {
                output[s.ShardId] = s.SequenceNumberRange;
            }

            start = desc.LastEvaluatedShardId;
            if (string.IsNullOrEmpty(start))
            {
                return output;
            }
        }

        throw Fail("DescribeStream kept paging past 20 pages of shards");
    }
}
