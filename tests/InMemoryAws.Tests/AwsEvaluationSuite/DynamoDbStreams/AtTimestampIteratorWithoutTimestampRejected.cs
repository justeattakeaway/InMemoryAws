// Translated from behavioral/dynamodbstreams/check_at_timestamp_iterator_without_timestamp_rejected.py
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

/// <summary>dynamodbstreams.at-timestamp-iterator-without-timestamp-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AtTimestampIteratorWithoutTimestampRejected
{
    private const string Check = "at-timestamp-iterator-without-timestamp-rejected";
    private const string MissingTimestamp =
        "One or more parameter values were invalid: " +
        "Valid timestamp must be provided when the iterator type is AT_TIMESTAMP";

    /// <summary>
    /// GetShardIterator with type AT_TIMESTAMP and no Timestamp is refused with a ValidationException,
    /// while the same request carrying a past Timestamp mints an iterator that reads the shard.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.at-timestamp-iterator-without-timestamp-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        const double Budget = 180.0;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsnots-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("ticket", KeyType.HASH)],
            AttributeDefinitions = [new("ticket", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            StreamSpecification = new StreamSpecification { StreamEnabled = true, StreamViewType = StreamViewType.KEYS_ONLY },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var streamArn = created.TableDescription.LatestStreamArn;
        ctx.OnCleanup(DropTableWhenSettled(ddb, streams, table, streamArn));
        Ensure(
            streamArn is not null && streamArn.Contains($":table/{table}/stream/", StringComparison.Ordinal),
            $"CreateTable must return the new stream's ARN under the table, got {Py.Repr(streamArn)}");
        var shardIds = await ReadyShards(streams, streamArn!, Budget);
        await ddb.PutItemAsync(table, Item(("ticket", S("ticket-42"))));

        // Positive control: the legal neighbour, AT_TIMESTAMP with a Timestamp, reads the write.
        var anHourAgo = (FidelityTime.UtcNow - TimeSpan.FromHours(1)).UtcDateTime;
        (string Shard, Streams.Record Record)? found = null;
        for (var round = 0; round < 3 && found is null; round++)
        {
            foreach (var sid in shardIds)
            {
                var it = await Iterator(streams, streamArn!, sid, ShardIteratorType.AT_TIMESTAMP, timestamp: anHourAgo);
                var (rec, _) = await NextRecord(streams, it, 4.0);
                if (rec is not null)
                {
                    found = (sid, rec);
                    break;
                }
            }
        }

        Ensure(
            found is not null,
            $"an AT_TIMESTAMP iterator from an hour ago read no record from any of the {shardIds.Count} shards after a write");
        var (shard, record) = found!.Value;
        Ensure(Py.Equal(record.Dynamodb.Keys, Item(("ticket", S("ticket-42")))), Py.Repr(record.Dynamodb));

        var error = await FidelityContext.CaptureError(() => streams.GetShardIteratorAsync(new Streams.GetShardIteratorRequest
        {
            StreamArn = streamArn, ShardId = shard, ShardIteratorType = ShardIteratorType.AT_TIMESTAMP,
        }));
        Ensure(error is not null, "the request was expected to be refused but returned an iterator");
        var got = (error!.Code, error.Message ?? string.Empty);
        Ensure(
            got == ("ValidationException", MissingTimestamp),
            $"AT_TIMESTAMP without a Timestamp must be refused as {Py.Repr(("ValidationException", MissingTimestamp))}, got {Py.Repr(got)}");

        // The identical request with its Timestamp restored is accepted on the same shard.
        var again = await Iterator(streams, streamArn!, shard, ShardIteratorType.AT_TIMESTAMP, timestamp: anHourAgo);
        var (reread, _) = await NextRecord(streams, again, Budget);
        Ensure(
            reread is not null && reread.Dynamodb.SequenceNumber == record.Dynamodb.SequenceNumber,
            "after the refusal, AT_TIMESTAMP with its Timestamp must read the same first record; got " +
            Py.Repr(reread?.Dynamodb.SequenceNumber));
    }
}
