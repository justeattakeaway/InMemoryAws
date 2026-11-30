// Translated from behavioral/dynamodb/check_ddb_wf_per_workflow_gsi_queries_reproduce_the_scan_grouping.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-per-workflow-gsi-queries-reproduce-the-scan-grouping</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfPerWorkflowGsiQueriesReproduceTheScanGrouping
{
    private const string Check = "ddb-wf-per-workflow-gsi-queries-reproduce-the-scan-grouping";

    /// <summary>
    /// Grouping by workflow via Scan equals one GSI Query per workflow, with differing ScannedCount.
    /// A key-condition Query examines only its own partition, so its ScannedCount equals its Count.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-per-workflow-gsi-queries-reproduce-the-scan-grouping")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-grp-", null, WorkflowIndex(ProjectionType.ALL));
        await PollIndex(ddb, name, WfIndex, Rows.Count);

        var scan = await ScanAll(ddb, name, r => r.ProjectionExpression = "workflowId");
        var scanned = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in scan.Items)
        {
            scanned[row["workflowId"].S] = scanned.GetValueOrDefault(row["workflowId"].S) + 1;
        }

        Ensure(scan.Scanned == Rows.Count, $"the scan route examined {scan.Scanned} items, expected {Rows.Count}");

        var queried = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var workflow in scanned.Keys)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = WfIndex,
                KeyConditionExpression = "workflowId = :w",
                ExpressionAttributeValues = Item((":w", S(workflow))),
            });
            queried[workflow] = page.Count ?? 0;
            Ensure(
                page.ScannedCount == page.Count,
                $"the Query for workflow {Py.Repr(workflow)} examined {page.ScannedCount} items to " +
                $"return {page.Count}; a key-condition query must touch only its own partition");
            Ensure(
                page.ScannedCount < Rows.Count || page.Count == Rows.Count,
                $"the Query for {Py.Repr(workflow)} examined the whole {Rows.Count}-item table " +
                $"({page.ScannedCount}) while returning only {page.Count} items");
        }

        Ensure(
            Py.Equal(queried, scanned),
            $"the per-workflow Query grouping is {Py.Repr(queried)} and the scan grouping is {Py.Repr(scanned)}; two " +
            "routes to one grouping must agree");
        var want = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in Rows)
        {
            want[row.WorkflowId!] = want.GetValueOrDefault(row.WorkflowId!) + 1;
        }

        Ensure(Py.Equal(queried, want), $"the grouping is {Py.Repr(queried)}, expected {Py.Repr(want)}");
    }
}
