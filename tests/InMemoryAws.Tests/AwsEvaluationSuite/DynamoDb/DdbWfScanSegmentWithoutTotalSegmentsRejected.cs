// Translated from behavioral/dynamodb/check_ddb_wf_scan_segment_without_total_segments_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-scan-segment-without-total-segments-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfScanSegmentWithoutTotalSegmentsRejected
{
    private const string Check = "ddb-wf-scan-segment-without-total-segments-rejected";

    /// <summary>
    /// A parallel Scan naming Segment without TotalSegments is rejected on a global secondary
    /// index exactly as it is on the base table; supplying both, or neither, partitions it correctly.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-scan-segment-without-total-segments-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-seg-", null, WorkflowIndex(ProjectionType.ALL));
        List<string> ids = [.. Rows.Select(r => r.Id).Order(StringComparer.Ordinal)];

        // _index_scan_all: every item the GSI lists, across all pages.
        async Task<List<Dictionary<string, AttributeValue>>> IndexScanAll() =>
            (await ScanAll(ddb, name, r =>
            {
                r.IndexName = WfIndex;
                r.ConsistentRead = null;
            })).Items;

        // _poll_index_visible: the GSI's items, polled until eventual consistency has caught up.
        var visible = await Poll(IndexScanAll, items => items.Count >= Rows.Count, timeoutSeconds: 60.0, intervalSeconds: 1);
        Ensure(
            Ids(visible).SequenceEqual(ids),
            $"the GSI listed {Py.Repr(Ids(visible))} within the poll budget, " +
            $"expected {Py.Repr(ids)}; the rejection below would not be about a disrupted index");

        async Task<List<string>> TwoSegments()
        {
            var seen = new List<string>();
            for (var segment = 0; segment < 2; segment++)
            {
                var page = await ddb.ScanAsync(new ScanRequest { TableName = name, IndexName = WfIndex, Segment = segment, TotalSegments = 2 });
                seen.AddRange(page.Items.Select(i => i["id"].S));
            }

            return [.. seen.Order(StringComparer.Ordinal)];
        }

        // Positive control: both parameters together partition the index exactly, as on the base table.
        var seenFirst = await TwoSegments();
        Ensure(
            seenFirst.SequenceEqual(ids),
            $"the two-segment index control read {Py.Repr(seenFirst)}, expected every seeded id exactly once");

        // Break exactly one thing: name Segment on the index scan without its required partner.
        var error = await Error(() => ddb.ScanAsync(new ScanRequest { TableName = name, IndexName = WfIndex, Segment = 0 }));
        var want = (
            "ValidationException",
            "The TotalSegments parameter is required but was not present in the request when " +
            "Segment parameter is present");
        Ensure(
            error == want,
            $"GSI Scan with Segment and no TotalSegments answered {ErrorRepr(error)}, expected {ErrorRepr(want)}");

        // Beat 6: the identical well-formed call still partitions the index, unharmed by the refusal.
        var again = await TwoSegments();
        Ensure(
            again.SequenceEqual(ids),
            $"the two-segment index control read {Py.Repr(again)} after the rejection, expected {Py.Repr(ids)}");

        // The independent terminal read: an unsegmented index scan, a different shape of call entirely.
        var plain = await IndexScanAll();
        Ensure(
            Ids(plain).SequenceEqual(ids),
            $"the unsegmented index scan read {Py.Repr(Ids(plain))}, expected {Py.Repr(ids)}");
    }
}
