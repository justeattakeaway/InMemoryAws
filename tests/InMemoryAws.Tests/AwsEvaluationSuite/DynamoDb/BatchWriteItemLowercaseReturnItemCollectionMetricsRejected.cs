// Translated from behavioral/dynamodb/check_batch_write_item_lowercase_return_item_collection_metrics_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-lowercase-return-item-collection-metrics-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemLowercaseReturnItemCollectionMetricsRejected
{
    private const string Check = "batch-write-item-lowercase-return-item-collection-metrics-rejected";

    /// <summary>
    /// ReturnItemCollectionMetrics is case-sensitive: 'size' refuses the BatchWriteItem and writes
    /// none of its items, while 'SIZE' writes them and reports their LSI item collection.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-lowercase-return-item-collection-metrics-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bwicm-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions =
            [
                new AttributeDefinition("account", ScalarAttributeType.S),
                new AttributeDefinition("txn", ScalarAttributeType.S),
                new AttributeDefinition("amount", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("account", KeyType.HASH), new KeySchemaElement("txn", KeyType.RANGE)],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "account-by-amount",
                    KeySchema = [new KeySchemaElement("account", KeyType.HASH), new KeySchemaElement("amount", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        // The .NET SDK sends a ReturnItemCollectionMetrics constant in its canonical spelling
        // ("size" goes as "SIZE"), so the refused value goes as a raw request, as boto3 sends it.
        var body = JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["RequestItems"] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [table] = new[] { ("t-1", "5"), ("t-2", "9") }.Select(e => new
                {
                    PutRequest = new { Item = new { account = new { S = "acct-refused" }, txn = new { S = e.Item1 }, amount = new { N = e.Item2 } } },
                }).ToArray(),
            },
            ["ReturnItemCollectionMetrics"] = "size",
        });
        var response = await ctx.DynamoDbRaw("BatchWriteItem", body);
        Ensure(response.StatusCode != HttpStatusCode.OK, $"the call was expected to be refused but returned {response.Body}");
        var got = (response.ErrorCode, response.ErrorMessage);
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'size' at 'returnItemCollectionMetrics' failed to " +
                "satisfy constraint: Member must satisfy enum value set: [SIZE, NONE]"),
            $"ReturnItemCollectionMetrics='size' answered {Py.Repr(got)}");
        var refusedCollection = await Collection(ddb, table, "acct-refused");
        Ensure(refusedCollection.Count == 0, $"the refused batch still wrote items: {Py.Repr(refusedCollection)}");

        var done = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [table] = Puts("acct-kept", ("t-1", "5"), ("t-2", "9")) },
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        Ensure(done.UnprocessedItems is not { Count: > 0 }, $"the SIZE batch left {Py.Repr(done.UnprocessedItems)}");
        var metrics = done.ItemCollectionMetrics ?? [];
        Ensure(metrics.Keys.SequenceEqual([table]), $"item collection metrics name tables {Py.Repr(metrics.Keys)}");
        var keys = metrics[table].Select(m => m.ItemCollectionKey).ToList();
        Ensure(
            keys.Count > 0 && keys.All(k => Py.Equal(k, Item(("account", S("acct-kept"))))),
            $"item collection keys were {Py.Repr(keys)}, expected only the written partition");
        var ranges = metrics[table].Select(m => m.SizeEstimateRangeGB ?? []).ToList();
        Ensure(
            ranges.All(r => r.Count == 2 && 0 <= r[0] && r[0] <= r[1]),
            $"SizeEstimateRangeGB values were {Py.Repr(ranges)}, expected [lower, upper] pairs");
        var kept = await Collection(ddb, table, "acct-kept");
        Ensure(kept.SequenceEqual(["t-1", "t-2"]), $"the SIZE batch's items read back as {Py.Repr(kept)}");
    }

    private static List<WriteRequest> Puts(string account, params (string Txn, string Amount)[] entries) =>
    [
        .. entries.Select(e => new WriteRequest
        {
            PutRequest = new PutRequest { Item = Item(("account", S(account)), ("txn", S(e.Txn)), ("amount", N(e.Amount))) },
        }),
    ];

    private static async Task<List<string>> Collection(IAmazonDynamoDB ddb, string table, string account)
    {
        var items = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            ConsistentRead = true,
            KeyConditionExpression = "account = :a",
            ExpressionAttributeValues = Item((":a", S(account))),
        })).Items;
        return [.. items.Select(i => i["txn"].S)];
    }
}
