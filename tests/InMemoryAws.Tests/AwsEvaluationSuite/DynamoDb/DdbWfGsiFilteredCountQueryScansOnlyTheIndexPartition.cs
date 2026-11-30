// Translated from behavioral/dynamodb/check_ddb_wf_gsi_filtered_count_query_scans_only_the_index_partition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-gsi-filtered-count-query-scans-only-the-index-partition</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfGsiFilteredCountQueryScansOnlyTheIndexPartition
{
    private const string Check = "ddb-wf-gsi-filtered-count-query-scans-only-the-index-partition";

    private static readonly WfRow[] Items4 = [.. Rows, new("web-004", "2024-01-15T13:15:00Z", "wf-alpha", "failed")];

    /// <summary>
    /// A Select=COUNT GSI query for wf-alpha filtered on status reports ScannedCount 3 (the partition) and Count 2.
    /// The key condition bounds what is read and the filter what is counted, so neither number is the table's size.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-gsi-filtered-count-query-scans-only-the-index-partition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-gcnt-", Items4, WorkflowIndex(ProjectionType.ALL));
        List<string> alpha = [.. Items4.Where(r => r.WorkflowId == "wf-alpha").Select(r => r.Id)];
        List<string> done = [.. Items4.Where(r => r.WorkflowId == "wf-alpha" && r.Status == "completed").Select(r => r.Id)];
        Ensure(
            done.Count < alpha.Count && alpha.Count < Items4.Length,
            $"the seed cannot separate the three counts: {Py.Repr(Items4.Select(r => (r.Id, r.Timestamp, r.WorkflowId, r.Status)).ToList())}");

        // _poll_count: wait for the wf-alpha index partition to hold every wf-alpha entry (GSI propagation).
        await Poll(
            async () => (await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = WfIndex,
                Select = Select.COUNT,
                KeyConditionExpression = "workflowId = :w",
                ExpressionAttributeValues = Item((":w", S("wf-alpha"))),
            })).Count ?? 0,
            n => n == alpha.Count,
            timeoutSeconds: 120.0,
            failure: last => $"wf-alpha held {last} index entries after 120.0s, expected {alpha.Count}");
        QueryRequest Filtered(Select? select) => new()
        {
            TableName = name,
            IndexName = WfIndex,
            Select = select,
            KeyConditionExpression = "workflowId = :w",
            FilterExpression = "#s = :want",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":w", S("wf-alpha")), (":want", S("completed"))),
        };
        var resp = await ddb.QueryAsync(Filtered(Select.COUNT));
        Ensure(
            resp.ScannedCount == alpha.Count,
            $"ScannedCount is {resp.ScannedCount}, expected {alpha.Count}: a query reads only the " +
            $"wf-alpha index partition, not the {Items4.Length}-item table");
        Ensure(resp.Count == done.Count, $"Count is {resp.Count}, expected {done.Count} completed wf-alpha items");
        Ensure(resp.Items is null, $"Select=COUNT returned Items {Py.Repr(resp.Items)}");

        var items = (await ddb.QueryAsync(Filtered(null))).Items;
        List<string> wantDone = [.. done.Order(StringComparer.Ordinal)];
        Ensure(
            Ids(items).SequenceEqual(wantDone),
            $"the item-returning query matched {Py.Repr(Ids(items))}, expected {Py.Repr(wantDone)}");
    }
}
