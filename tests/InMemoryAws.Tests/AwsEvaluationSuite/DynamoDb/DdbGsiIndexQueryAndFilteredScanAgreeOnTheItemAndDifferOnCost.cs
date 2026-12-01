// Translated from behavioral/dynamodb/check_ddb_gsi_index_query_and_filtered_scan_agree_on_the_item_and_differ_on_cost.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-index-query-and-filtered-scan-agree-on-the-item-and-differ-on-cost</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiIndexQueryAndFilteredScanAgreeOnTheItemAndDifferOnCost
{
    private const string Check = "ddb-gsi-index-query-and-filtered-scan-agree-on-the-item-and-differ-on-cost";

    /// <summary>
    /// Fetching one record via the TaskId GSI and via a filtered scan returns the identical item, but
    /// the index query scans one item while the scan examines the whole table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-index-query-and-filtered-scan-agree-on-the-item-and-differ-on-cost")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-route-");
        await Seed(ctx, name);
        var target = Records.First(r => r.TaskId == "TASK012");
        var arrived = await PollIndexCount(ddb, name, "TaskId", Records.Count);
        Ensure(arrived == Records.Count, $"the TaskId index held {arrived} of {Records.Count} items; nothing below grades yet");

        var indexed = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "TaskId",
            KeyConditionExpression = "TaskId = :tid",
            ExpressionAttributeValues = Item((":tid", S(target.TaskId))),
        });
        var filtered = await ScanAll(ddb, name, r =>
        {
            r.FilterExpression = "TaskId = :tid";
            r.ExpressionAttributeValues = Item((":tid", S(target.TaskId)));
        });
        var filteredItems = filtered.Items;
        var filteredScanned = filtered.Scanned;

        Ensure(indexed.Count == 1, $"the index query returned {Py.Repr(indexed.Count)} items for TaskId {Py.Repr(target.TaskId)}, expected 1");
        Ensure(filteredItems.Count == 1, $"the filtered scan returned {filteredItems.Count} items, expected 1");
        Ensure(
            Py.Equal(indexed.Items[0], filteredItems[0]) && Py.Equal(filteredItems[0], ItemOf(target)),
            $"the two routes returned {Py.Repr(indexed.Items[0])} and {Py.Repr(filteredItems[0])}; both must be " +
            $"the seeded {Py.Repr(ItemOf(target))}");
        Ensure(
            indexed.ScannedCount == 1,
            $"the index query examined {Py.Repr(indexed.ScannedCount)} items to return 1; an index query " +
            "reads only its own partition");
        Ensure(
            filteredScanned == Records.Count,
            $"the filtered scan examined {filteredScanned} items, expected the whole table " +
            $"({Records.Count})");
        Ensure(
            indexed.ScannedCount < filteredScanned,
            $"the index examined {Py.Repr(indexed.ScannedCount)} items and the scan {filteredScanned}; " +
            "an emulator serving the index by scanning reports these as equal");
    }
}
