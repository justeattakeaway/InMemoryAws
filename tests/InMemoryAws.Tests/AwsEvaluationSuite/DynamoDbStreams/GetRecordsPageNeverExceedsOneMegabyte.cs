// Translated from behavioral/dynamodbstreams/check_get_records_page_never_exceeds_one_megabyte.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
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

/// <summary>dynamodbstreams.get-records-page-never-exceeds-one-megabyte</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetRecordsPageNeverExceedsOneMegabyte
{
    private const string Check = "get-records-page-never-exceeds-one-megabyte";
    private const int OneMb = 1024 * 1024;
    private const int Revisions = 4;

    // Four revisions of this size total well over 1 MB; any three stay under it.
    private const int BlobChars = 320_000;

    /// <summary>
    /// GetRecords returns at most 1 MB of stream records per call even when Limit allows 1000, so
    /// four ~320 KB revisions never arrive in one page, yet chaining the iterator yields all four.
    /// </summary>
    [Test]
    [DisplayName("dynamodbstreams.get-records-page-never-exceeds-one-megabyte")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var streams = ctx.DynamoStreams;
        const double Budget = 180.0;
        var table = FidelityContext.UniqueName("sim2real-behav-dbsmb-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("blob_id", KeyType.HASH)],
            AttributeDefinitions = [new("blob_id", ScalarAttributeType.S)],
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
        for (var rev = 1; rev <= Revisions; rev++)
        {
            var filler = new string((char)('a' + rev), BlobChars);
            await ddb.PutItemAsync(table, Item(("blob_id", S("large-payload")), ("rev", N(rev.ToString(CultureInfo.InvariantCulture))), ("body", S(filler))));
        }

        var pages = shardIds.ToDictionary(sid => sid, _ => new List<List<Streams.Record>>(), StringComparer.Ordinal);
        var cursors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var sid in shardIds)
        {
            cursors[sid] = await Iterator(streams, streamArn!, sid, ShardIteratorType.TRIM_HORIZON);
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Budget);
        while (pages.Values.Sum(v => v.Sum(p => p.Count)) < Revisions)
        {
            if (FidelityTime.UtcNow > deadline)
            {
                break;
            }

            // Once one shard holds records, only that shard is read on.
            var found = shardIds.Where(sid => pages[sid].Count > 0).ToList();
            var progressed = false;
            foreach (var sid in found.Count > 0 ? found : shardIds)
            {
                if (string.IsNullOrEmpty(cursors[sid]))
                {
                    continue;
                }

                var page = await streams.GetRecordsAsync(new Streams.GetRecordsRequest { ShardIterator = cursors[sid], Limit = 1000 });
                if (page.Records is { Count: > 0 })
                {
                    pages[sid].Add(page.Records);
                    progressed = true;
                }

                cursors[sid] = page.NextShardIterator;
            }

            if (!progressed)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        var holding = pages.Where(p => p.Value.Count > 0).ToList();
        Ensure(
            holding.Count == 1,
            $"every revision of one key must sit on one shard; shards holding records: {holding.Count} of {shardIds.Count}");
        var shardPages = holding[0].Value;
        var all = shardPages.SelectMany(p => p).ToList();
        var revs = all.Select(r => int.Parse(r.Dynamodb.NewImage["rev"].N, CultureInfo.InvariantCulture)).ToList();
        Ensure(
            revs.SequenceEqual(Enumerable.Range(1, Revisions)),
            $"chaining NextShardIterator must yield every revision once, in write order; got {Py.Repr(revs)}");
        foreach (var rec in all)
        {
            var body = rec.Dynamodb.NewImage["body"].S;
            var rev = int.Parse(rec.Dynamodb.NewImage["rev"].N, CultureInfo.InvariantCulture);
            Ensure(
                body == new string((char)('a' + rev), BlobChars),
                $"revision {rev} carried a body of {body.Length} characters, not its written {BlobChars}-character value");
        }

        var perPage = shardPages.Select(p => p.Count).ToList();
        Ensure(
            perPage.Max() < Revisions,
            $"a page of {Revisions} records of about {BlobChars} bytes each exceeds 1 MB; records per page were {Py.Repr(perPage)}");
        var sizes = shardPages.Select(p => p.Sum(r => r.Dynamodb.SizeBytes ?? 0)).ToList();
        Ensure(
            sizes.All(s => s <= OneMb),
            $"every GetRecords page must hold at most {OneMb} bytes of records; page sizes were {Py.Repr(sizes)}");
        Ensure(
            all.All(r => r.Dynamodb.SizeBytes > BlobChars),
            $"each record's SizeBytes must count its {BlobChars}-character image; got {Py.Repr(all.Select(r => r.Dynamodb.SizeBytes).ToList())}");
    }
}
