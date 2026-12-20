// Translated from behavioral/dynamodb/check_batch_write_item_collection_metrics_list_only_the_lsi_table.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-collection-metrics-list-only-the-lsi-table</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemCollectionMetricsListOnlyTheLsiTable
{
    private const string Check = "batch-write-item-collection-metrics-list-only-the-lsi-table";

    /// <summary>
    /// BatchWriteItem with ReturnItemCollectionMetrics=SIZE lists only the table that has an LSI,
    /// with one partition-key-only entry per item collection written, and nothing for a plain table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-collection-metrics-list-only-the-lsi-table")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var indexed = FidelityContext.UniqueName("sim2real-behav-icmlsi-");
        var plain = FidelityContext.UniqueName("sim2real-behav-icmflat-");
        List<Tag> tag = [new Tag { Key = "sim2real", Value = Check }];

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = indexed,
            KeySchema = [new KeySchemaElement("owner", KeyType.HASH), new KeySchemaElement("entry", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("owner", ScalarAttributeType.S),
                new AttributeDefinition("entry", ScalarAttributeType.S),
                new AttributeDefinition("rank", ScalarAttributeType.N),
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-rank",
                    KeySchema = [new KeySchemaElement("owner", KeyType.HASH), new KeySchemaElement("rank", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = tag,
        });
        ctx.OnCleanup(DropTable(ddb, indexed, waitMaxAttempts: 150));
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = plain,
            KeySchema = [new KeySchemaElement("owner", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("owner", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = tag,
        });
        ctx.OnCleanup(DropTable(ddb, plain, waitMaxAttempts: 150));
        foreach (var name in new[] { indexed, plain })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        }

        static WriteRequest Put(string owner, string entry, int rank) =>
            new() { PutRequest = new PutRequest { Item = Item(("owner", S(owner)), ("entry", S(entry)), ("rank", N(rank.ToString(System.Globalization.CultureInfo.InvariantCulture)))) } };

        var first = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new()
            {
                [indexed] = [Put("ada", "e1", 7), Put("ada", "e2", 3), Put("bo", "e1", 5)],
                [plain] = [new WriteRequest { PutRequest = new PutRequest { Item = Item(("owner", S("ada")), ("note", S("flat"))) } }],
            },
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        Ensure((first.UnprocessedItems?.Count ?? 0) == 0, $"a four-item batch left work unprocessed: {Py.Repr(first.UnprocessedItems)}");
        var metrics = first.ItemCollectionMetrics ?? [];
        Ensure(
            metrics.Count == 1 && metrics.ContainsKey(indexed),
            $"only the table with an LSI is listed; got {metrics.Count} table entries, " +
            $"indexed listed={Py.Repr(metrics.ContainsKey(indexed))}, plain listed={Py.Repr(metrics.ContainsKey(plain))}");
        var keys = CollectionKeys(metrics, indexed);
        Ensure(
            keys.SequenceEqual(["ada", "bo"]),
            $"one entry per item collection written, however many puts it took; got collection keys {Py.Repr(keys)}");

        var ranked = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = indexed,
            IndexName = "by-rank",
            KeyConditionExpression = "#o = :o",
            ExpressionAttributeNames = Names(("#o", "owner")),
            ExpressionAttributeValues = Item((":o", S("ada"))),
            ConsistentRead = true,
        })).Items;
        var order = ranked.Select(i => (i["entry"].S, i["rank"].N)).ToList();
        Ensure(order.SequenceEqual([("e2", "3"), ("e1", "7")]), $"the LSI holds both ada items in rank order, got {Py.Repr(order)}");
        var flat = await ddb.ConsistentItem(plain, Item(("owner", S("ada"))));
        Ensure(
            Py.Equal(flat, Item(("owner", S("ada")), ("note", S("flat")))),
            $"the plain table holds its put, got {Py.Repr(flat)}");

        var second = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new()
            {
                [indexed] = [new WriteRequest { DeleteRequest = new DeleteRequest { Key = Item(("owner", S("bo")), ("entry", S("e1"))) } }],
                [plain] = [new WriteRequest { PutRequest = new PutRequest { Item = Item(("owner", S("cy"))) } }],
            },
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        Ensure((second.UnprocessedItems?.Count ?? 0) == 0, $"a two-item batch left work unprocessed: {Py.Repr(second.UnprocessedItems)}");
        keys = CollectionKeys(second.ItemCollectionMetrics ?? [], indexed);
        Ensure(keys.SequenceEqual(["bo"]), $"a delete on the LSI table reports its collection, got {Py.Repr(keys)}");
        var gone = await ddb.ConsistentItem(indexed, Item(("owner", S("bo")), ("entry", S("e1"))));
        Ensure(gone is null, $"the deleted item is still readable: {Py.Repr(gone)}");

        var third = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [plain] = [new WriteRequest { PutRequest = new PutRequest { Item = Item(("owner", S("dee"))) } }] },
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        Ensure(
            (third.ItemCollectionMetrics?.Count ?? 0) == 0,
            $"a batch touching only a table without an LSI reports no collections, got {Py.Repr(third.ItemCollectionMetrics)}");
    }

    /// <summary>The partition key values named by the metrics entries for one table, sorted.</summary>
    private static List<string> CollectionKeys(Dictionary<string, List<ItemCollectionMetrics>> metrics, string table)
    {
        var keys = new List<string>();
        foreach (var entry in metrics[table])
        {
            var key = entry.ItemCollectionKey;
            Ensure(
                key.Count == 1 && key.ContainsKey("owner"),
                $"an ItemCollectionKey names the partition key alone, got attributes {Py.Repr(Sorted(key.Keys))}");
            var (low, high) = (entry.SizeEstimateRangeGB[0], entry.SizeEstimateRangeGB[1]);
            Ensure(0 <= low && low <= high, $"size estimate bounds must be ordered and non-negative: {Py.Repr(entry.SizeEstimateRangeGB)}");
            keys.Add(key["owner"].S);
        }

        return Sorted(keys);
    }
}
