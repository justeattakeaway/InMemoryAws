// Translated from behavioral/dynamodb/check_ddb_ss_all_projected_attributes_on_a_base_table_scan_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-all-projected-attributes-on-a-base-table-scan-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsAllProjectedAttributesOnABaseTableScanRejected
{
    private const string Check = "ddb-ss-all-projected-attributes-on-a-base-table-scan-rejected";

    private const string Gsi = "category-index";

    /// <summary>
    /// Select=ALL_PROJECTED_ATTRIBUTES on a base-table scan (no IndexName) is rejected; the same
    /// value on a scan through a GSI is accepted and returns exactly what that index projects -- its
    /// key, the table's key and its declared NonKeyAttributes -- nothing else from the base item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-all-projected-attributes-on-a-base-table-scan-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "proj", configure: r =>
        {
            r.AttributeDefinitions.Add(new AttributeDefinition("category", ScalarAttributeType.S));
            r.GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Gsi,
                    KeySchema = [new KeySchemaElement("category", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["status"] },
                },
            ];
        }, beforeSeed: table => WaitForGsiActive(ddb, table, Gsi));
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.ALL_PROJECTED_ATTRIBUTES }));
        Ensure(code == "ValidationException", $"the request raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
        Ensure(
            message == "1 validation error detected: ALL_PROJECTED_ATTRIBUTES can be used only when Querying " +
            "using an IndexName",
            $"expected AWS's exact ValidationException message, got {Py.Repr(message)}");

        var ok = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.ALL_ATTRIBUTES, ConsistentRead = true });
        List<int> lengths = [.. ok.Items.Select(i => i.Count).Order()];
        Ensure(
            lengths.SequenceEqual(Enumerable.Repeat(7, Rows.Count)),
            "the ALL_ATTRIBUTES control on the base table returned attribute counts " +
            $"{Py.Repr(lengths)}");

        // The same Select value, with the one thing it actually needs (an IndexName), is legal and
        // bounded to the index's own projection -- the positive control for the rejection above.
        var items = await ScanIndexUntil(ddb, name, Gsi, Select.ALL_PROJECTED_ATTRIBUTES, Rows.Count);
        var byId = items.ToDictionary(i => i["id"].S, StringComparer.Ordinal);
        List<string> ids = [.. byId.Keys.Order(StringComparer.Ordinal)];
        Ensure(ids.SequenceEqual(AllIds), $"the {Gsi} scan returned ids {Py.Repr(ids)}, expected every seeded id");
        var expectedStatus = Rows.ToDictionary(r => r.Id, r => r.Status, StringComparer.Ordinal);
        foreach (var (rid, item) in byId)
        {
            Ensure(
                item.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(["id", "timestamp", "category", "status"]),
                $"{Gsi} projects only the table key, its own key and the included 'status' " +
                $"attribute; item {rid} came back with {Py.Repr(item.Keys.Order(StringComparer.Ordinal).ToList())}");
            Ensure(
                item["status"].S == expectedStatus[rid],
                $"item {rid}: expected status {Py.Repr(expectedStatus[rid])}, got {Py.Repr(item["status"].S)}");
        }
    }

    /// <summary><c>_wait_for_gsi_active</c>: blocks until the index reports ACTIVE; raises rather than returning a stale status.</summary>
    private static async Task WaitForGsiActive(IAmazonDynamoDB ddb, string table, string index, double deadlineSeconds = 300)
    {
        var clock = FidelityTime.StartNew();
        string? status = null;
        while (clock.Elapsed.TotalSeconds < deadlineSeconds)
        {
            var described = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = table })).Table;
            status = (described.GlobalSecondaryIndexes ?? []).FirstOrDefault(i => i.IndexName == index)?.IndexStatus?.Value;
            if (status == "ACTIVE")
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"{index} never became ACTIVE within {deadlineSeconds}s, last saw {Py.Repr(status)}");
    }

    /// <summary>
    /// <c>_scan_index_until</c>: every item a scan through the index returns once it converges on
    /// <paramref name="expectedCount"/> items. A GSI scan is eventually consistent and ConsistentRead is
    /// not legal on one, so convergence is polled rather than demanded on the first try.
    /// </summary>
    private static async Task<List<Dictionary<string, AttributeValue>>> ScanIndexUntil(
        IAmazonDynamoDB ddb, string table, string index, Select select, int expectedCount, double deadlineSeconds = 60)
    {
        var clock = FidelityTime.StartNew();
        List<Dictionary<string, AttributeValue>> items = [];
        while (clock.Elapsed.TotalSeconds < deadlineSeconds)
        {
            items = (await ddb.ScanAsync(new ScanRequest { TableName = table, IndexName = index, Select = select })).Items ?? [];
            if (items.Count >= expectedCount)
            {
                return items;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail(
            $"{index} scan never converged to {expectedCount} items within {deadlineSeconds}s, last saw " +
            $"{items.Count}");
    }
}
