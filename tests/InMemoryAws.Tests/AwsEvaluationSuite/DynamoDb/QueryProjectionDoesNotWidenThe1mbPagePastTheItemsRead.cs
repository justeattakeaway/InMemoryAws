// Translated from behavioral/dynamodb/check_query_projection_does_not_widen_the_1mb_page_past_the_items_read.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.query-projection-does-not-widen-the-1mb-page-past-the-items-read</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueryProjectionDoesNotWidenThe1mbPagePastTheItemsRead
{
    private const string Check = "query-projection-does-not-widen-the-1mb-page-past-the-items-read";
    private const int Items = 40;
    private const int PadBytes = 40_000;
    private const string Partition = "ledger";
    private const int SeedAttempts = 20;

    /// <summary>
    /// Query's 1 MB page is measured on the items read, so projecting only the keys returns the same
    /// item count and LastEvaluatedKey as the full read, and paging still visits every item once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.query-projection-does-not-widen-the-1mb-page-past-the-items-read")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qproj-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var pad = new string('p', PadBytes);
        for (var start = 0; start < Items; start += 20)
        {
            await WriteAll(ddb, new()
            {
                [table] = [.. Enumerable.Range(start, 20).Select(i => new WriteRequest(new PutRequest(Item(
                    ("pk", S(Partition)), ("sk", S(SortKey(i))), ("pad", S(pad))))))],
            });
        }

        QueryRequest Base(string? projection = null, Dictionary<string, AttributeValue>? start = null) => new()
        {
            TableName = table,
            KeyConditionExpression = "pk = :p",
            ExpressionAttributeValues = Item((":p", S(Partition))),
            ConsistentRead = true,
            ProjectionExpression = projection,
            ExclusiveStartKey = start,
        };

        var full = await ddb.QueryAsync(Base());
        var keysOnly = await ddb.QueryAsync(Base("pk, sk"));
        Ensure(
            full.Count > 0 && full.Count < Items,
            $"{Items} items of about {PadBytes} bytes exceed 1 MB, yet the first full page held {full.Count}");
        Ensure(
            keysOnly.Count == full.Count,
            $"projecting only the keys gave a first page of {keysOnly.Count} items, the full read {full.Count}");
        var wantLek = Item(("pk", S(Partition)), ("sk", S(SortKey((full.Count ?? 0) - 1))));
        Ensure(Py.Equal(full.LastEvaluatedKey, wantLek), $"full read LastEvaluatedKey {Py.Repr(full.LastEvaluatedKey)}");
        Ensure(
            Py.Equal(keysOnly.LastEvaluatedKey, wantLek),
            $"keys-only read LastEvaluatedKey {Py.Repr(keysOnly.LastEvaluatedKey)}, expected {Py.Repr(wantLek)}");
        var shapes = keysOnly.Items.Select(item => string.Join(",", Sorted(item.Keys))).ToHashSet();
        Ensure(shapes.SetEquals(["pk,sk"]), $"the projected page carried attribute sets {Py.Repr(shapes.Order().ToList())}");

        var seen = keysOnly.Items.Select(item => item["sk"].S).ToList();
        var cursor = keysOnly.LastEvaluatedKey;
        for (var i = 0; i < Items; i++)
        {
            var page = await ddb.QueryAsync(Base("pk, sk", cursor));
            seen.AddRange((page.Items ?? []).Select(item => item["sk"].S));
            cursor = page.LastEvaluatedKey;
            if (cursor is not { Count: > 0 })
            {
                break;
            }
        }

        Ensure(
            seen.SequenceEqual(Enumerable.Range(0, Items).Select(SortKey)),
            $"paging the keys-only query visited {seen.Count} keys, {seen.Distinct().Count()} distinct; expected all {Items} in order");
    }

    private static string SortKey(int i) => $"entry-{i:000}";

    /// <summary>Resend UnprocessedItems with capped exponential backoff and full jitter until all land.</summary>
    private static async Task WriteAll(IAmazonDynamoDB ddb, Dictionary<string, List<WriteRequest>> pending)
    {
        for (var attempt = 0; attempt < SeedAttempts; attempt++)
        {
            pending = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = pending })).UnprocessedItems ?? [];
            if (pending.Count == 0)
            {
                return;
            }

#pragma warning disable CA5394 // Jitter, not security.
            await FidelityTime.Delay(TimeSpan.FromSeconds(Random.Shared.NextDouble() * Math.Min(1.0, 0.05 * Math.Pow(2, attempt))));
#pragma warning restore CA5394
        }

        var left = pending.Values.Sum(v => v.Count);
        throw Fail($"seeding left {left} item(s) unprocessed");
    }
}
