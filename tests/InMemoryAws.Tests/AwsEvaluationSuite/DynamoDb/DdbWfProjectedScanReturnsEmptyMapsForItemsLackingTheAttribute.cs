// Translated from behavioral/dynamodb/check_ddb_wf_projected_scan_returns_empty_maps_for_items_lacking_the_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-projected-scan-returns-empty-maps-for-items-lacking-the-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfProjectedScanReturnsEmptyMapsForItemsLackingTheAttribute
{
    private const string Check = "ddb-wf-projected-scan-returns-empty-maps-for-items-lacking-the-attribute";

    private static readonly WfRow[] Items4 = [.. Rows, new("web-004", "2024-01-15T13:05:00Z", null, "queued")];

    /// <summary>
    /// A Scan projecting only <c>workflowId</c> still returns one row per item: an item lacking it comes back as an empty map, counted.
    /// A caller deriving distinct workflow ids from the projection must see that row, not lose it.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ProjectionExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-projected-scan-returns-empty-maps-for-items-lacking-the-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-sparse-", Items4);

        var scan = await ScanAll(ddb, name, r => r.ProjectionExpression = "workflowId");
        var rows = scan.Items;

        Ensure(
            scan.Count == Items4.Length && scan.Scanned == Items4.Length,
            $"the projected scan reported Count={scan.Count} ScannedCount={scan.Scanned}, expected both " +
            $"{Items4.Length}: a projection narrows attributes, never the item set");
        Ensure(
            rows.Count == Items4.Length,
            $"the projected scan returned {rows.Count} rows, expected {Items4.Length}, one per item");
        var empty = rows.Count(r => r.Count == 0);
        var wantEmpty = Items4.Count(r => r.WorkflowId is null);
        Ensure(
            empty == wantEmpty,
            $"{empty} rows came back as an empty map, expected {wantEmpty}: the item without " +
            $"workflowId must be returned as {{}}, not dropped and not given a NULL; rows {Py.Repr(rows)}");
        var nonEmpty = rows.Where(r => r.Count > 0).Select(Shape).ToList();
        Ensure(
            nonEmpty.Count == Items4.Length - wantEmpty && nonEmpty.All(s => s.SequenceEqual(["workflowId"])),
            $"the non-empty rows carry {Py.Repr(nonEmpty)}; each must carry exactly workflowId, with the key " +
            "attributes withheld");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows.Where(r => r.Count > 0))
        {
            counts[row["workflowId"].S] = counts.GetValueOrDefault(row["workflowId"].S) + 1;
        }

        var want = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in Items4.Where(r => r.WorkflowId is not null))
        {
            want[item.WorkflowId!] = want.GetValueOrDefault(item.WorkflowId!) + 1;
        }

        Ensure(Py.Equal(counts, want), $"the multiplicity derived from the projection is {Py.Repr(counts)}, expected {Py.Repr(want)}");
    }
}
