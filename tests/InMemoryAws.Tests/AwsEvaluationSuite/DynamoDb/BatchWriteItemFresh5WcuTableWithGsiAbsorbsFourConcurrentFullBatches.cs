// Translated from behavioral/dynamodb/check_batch_write_item_fresh_5_wcu_table_with_gsi_absorbs_four_concurrent_full_batches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-fresh-5-wcu-table-with-gsi-absorbs-four-concurrent-full-batches</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemFresh5WcuTableWithGsiAbsorbsFourConcurrentFullBatches
{
    private const string Check = "batch-write-item-fresh-5-wcu-table-with-gsi-absorbs-four-concurrent-full-batches";
    private const int Units = 5;
    private const int Writers = 4;
    private const int PerCall = 25;
    private const string Index = "by-shard";
    private static readonly string Filler = new('f', 260); // keeps every item near 300 bytes, under the 1 KB write unit
    private const int AccrualS = 25; // 5 WCU unused for 20 s banks the 100 units the batches need, with margin

    /// <summary>
    /// Burst capacity lets a 5 WCU table with a 5 WCU index, idle for 25 s after ACTIVE, take
    /// four concurrent 25-item batches whole: every call returns an empty UnprocessedItems and all 100 items land.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-item-fresh-5-wcu-table-with-gsi-absorbs-four-concurrent-full-batches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var admin = ctx.Dynamo;
        // No SDK retries, so a throttled or partial call is seen as AWS answered it.
        var ddb = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-burst-");
        ProvisionedThroughput NewUnits() => new() { ReadCapacityUnits = Units, WriteCapacityUnits = Units };

        await admin.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = NewUnits(),
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("shard", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("shard", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                    ProvisionedThroughput = NewUnits(),
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await admin.DeleteTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
            }
        });

        var described = await WaitActive(ctx, admin, table);
        var tableUnits = described.ProvisionedThroughput;
        var indexUnits = described.GlobalSecondaryIndexes[0].ProvisionedThroughput;
        var observed = (tableUnits.ReadCapacityUnits, tableUnits.WriteCapacityUnits, indexUnits.ReadCapacityUnits, indexUnits.WriteCapacityUnits);
        Ensure(
            observed == (Units, Units, Units, Units),
            $"table and index must be provisioned at {Units} RCU / {Units} WCU each, " +
            $"DescribeTable read {Py.Repr(observed)}");

        // fixed-wait: burst accrual. Burst capacity banks unused provisioned throughput for up to
        // 300 s, and nothing reports the bank, so the table idles until 5 WCU x 20 s = 100 units.
        await FidelityTime.Delay(TimeSpan.FromSeconds(AccrualS));

        var batches = Enumerable.Range(0, Writers)
            .Select(w => Enumerable.Range(0, PerCall).Select(i => Put(w * PerCall + i)).ToList())
            .ToList();

        Task<BatchWriteItemResponse> Write(List<WriteRequest> batch) => ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [table] = batch },
            ReturnConsumedCapacity = ReturnConsumedCapacity.INDEXES,
        });

        BatchWriteItemResponse[] responses;
        using (ctx.Concurrently())
        {
            responses = await Task.WhenAll(batches.Select(batch => FidelityTime.Run(() => Write(batch))));
        }

        for (var n = 0; n < responses.Length; n++)
        {
            var resp = responses[n];
            var status = (int)resp.HttpStatusCode;
            Ensure(status == 200, $"batch {n} answered HTTP {status}, expected 200");
            var residue = resp.UnprocessedItems ?? [];
            Ensure(
                residue.Count == 0,
                $"batch {n}: burst capacity must absorb the write, so UnprocessedItems must be empty; " +
                $"{residue.GetValueOrDefault(table)?.Count ?? 0} of {PerCall} requests came back unprocessed");
            var consumed = resp.ConsumedCapacity ?? [];
            Ensure(
                consumed.Count == 1 && consumed[0].TableName == table,
                $"batch {n}: ConsumedCapacity must hold one entry for the table, got {Py.Repr(consumed.Select(c => DynamoDbItemKeyChecks.Shown(c)).ToList())}");
            var arms = (
                consumed[0].CapacityUnits,
                consumed[0].Table?.CapacityUnits,
                consumed[0].GlobalSecondaryIndexes?.GetValueOrDefault(Index)?.CapacityUnits);
            Ensure(
                arms == (2.0 * PerCall, 1.0 * PerCall, 1.0 * PerCall),
                $"batch {n}: {PerCall} sub-1 KB puts cost one write unit each on the table and on " +
                $"the index; (total, table, index) read {Py.Repr(arms)}");
        }

        var expected = Enumerable.Range(0, Writers * PerCall).Select(Key).Order(StringComparer.Ordinal).ToList();
        var landed = (await TableKeys(ddb, table)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            landed.SequenceEqual(expected),
            $"a consistent Scan must return exactly the {expected.Count} written keys; got " +
            $"{landed.Count} keys, symmetric difference {Py.Repr(landed.Except(expected).Concat(expected.Except(landed)).Order(StringComparer.Ordinal).Take(10).ToList())}");

        // Index reads are eventually consistent: poll until the index holds every item.
        var budgetS = BudgetS(ctx, 60.0);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        int indexed;
        while ((indexed = await IndexCount(ddb, table)) != expected.Count)
        {
            if (FidelityTime.UtcNow >= deadline)
            {
                throw Expired(
                    ctx,
                    $"the index must converge to {expected.Count} items within " +
                    $"{budgetS:F0}s, last Scan counted {indexed}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static string Key(int key) => "order-" + key.ToString("000", CultureInfo.InvariantCulture);

    private static WriteRequest Put(int key) => new()
    {
        PutRequest = new PutRequest
        {
            Item = Item(
                ("pk", S(Key(key))),
                ("shard", S("s" + (key % 10).ToString(CultureInfo.InvariantCulture))),
                ("body", S(Filler))),
        },
    };

    /// <summary>A poll's timeout: capS, bounded by the runner's remaining time less 5 s.</summary>
    private static double BudgetS(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 5.0));

    /// <summary>Raise for a lapsed wait: TimeoutError when the run budget ended it, else AssertionError.</summary>
    private static Exception Expired(FidelityContext ctx, string message) =>
        ctx.TimeLeftSeconds <= 6.0 ? new TimeoutException(message) : Fail(message);

    /// <summary>The table description once the table and every index read ACTIVE.</summary>
    private static async Task<TableDescription> WaitActive(FidelityContext ctx, IAmazonDynamoDB ddb, string table, double capS = 300.0)
    {
        var budgetS = BudgetS(ctx, capS);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        TableDescription? last = null;
        while (FidelityTime.UtcNow < deadline)
        {
            last = (await ddb.DescribeTableAsync(table)).Table;
            if (last.TableStatus == TableStatus.ACTIVE && last.GlobalSecondaryIndexes.All(i => i.IndexStatus == IndexStatus.ACTIVE))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Expired(ctx, $"table and index not ACTIVE within {budgetS:F0}s; last status {Py.Repr(last?.TableStatus)}");
    }

    private static async Task<List<string>> TableKeys(IAmazonDynamoDB ddb, string table)
    {
        var keys = new List<string>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ProjectionExpression = "pk", ExclusiveStartKey = start });
            keys.AddRange(page.Items.Select(item => item["pk"].S));
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return keys;
            }

            start = page.LastEvaluatedKey;
        }
    }

    private static async Task<int> IndexCount(IAmazonDynamoDB ddb, string table)
    {
        var total = 0;
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, IndexName = Index, Select = Select.COUNT, ExclusiveStartKey = start });
            total += page.Count ?? 0;
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return total;
            }

            start = page.LastEvaluatedKey;
        }
    }
}
