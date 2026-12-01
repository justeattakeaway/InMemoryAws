// Translated from behavioral/dynamodb/check_ddb_gsi_parallel_scan_segments_partition_the_index_exactly.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-parallel-scan-segments-partition-the-index-exactly</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiParallelScanSegmentsPartitionTheIndexExactly
{
    private const string Check = "ddb-gsi-parallel-scan-segments-partition-the-index-exactly";

    /// <summary>
    /// Four parallel scan segments against a GSI partition its items exactly: no two segments ever
    /// return the same item, and their union converges to the table. A GSI scan has no ConsistentRead,
    /// so the partition must hold while propagation is still catching up, not only once it is done.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-parallel-scan-segments-partition-the-index-exactly")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-par-", maxAttempts: 60);
        await Seed(ctx, name);
        const int totalSegments = 4;
        const string index = "TaskStatus_CreationTime";
        var want = Records.Select(r => (r.ContentId, r.TaskId)).ToHashSet();

        async Task<(Dictionary<int, HashSet<(string, string)>> PerSegment, Dictionary<int, int> Counts)> ScanIndexOnce()
        {
            var perSegment = new Dictionary<int, HashSet<(string, string)>>();
            var counts = new Dictionary<int, int>();
            for (var segment = 0; segment < totalSegments; segment++)
            {
                var keys = new HashSet<(string, string)>();
                var count = 0;
                Dictionary<string, AttributeValue>? start = null;
                while (true)
                {
                    var page = await ddb.ScanAsync(new ScanRequest
                    {
                        TableName = name,
                        IndexName = index,
                        Segment = segment,
                        TotalSegments = totalSegments,
                        ExclusiveStartKey = start,
                    });
                    keys.UnionWith(page.Items.Select(i => (i["ContentId"].S, i["TaskId"].S)));
                    count += page.Count ?? 0;
                    start = page.LastEvaluatedKey;
                    if (start is not { Count: > 0 })
                    {
                        break;
                    }
                }

                perSegment[segment] = keys;
                counts[segment] = count;
            }

            return (perSegment, counts);
        }

        // GSI propagation lags the base-table write, so poll for convergence; the disjointness check
        // runs on every attempt, not only the last, since a bad hash can duplicate an item long before
        // the index has caught up on the rest.
        var clock = FidelityTime.StartNew();
        Dictionary<int, HashSet<(string, string)>> perSegment;
        Dictionary<int, int> counts;
        HashSet<(string, string)> union;
        while (true)
        {
            (perSegment, counts) = await ScanIndexOnce();
            union = [];
            foreach (var (segment, keys) in perSegment)
            {
                var overlap = union.Intersect(keys).ToList();
                Ensure(
                    overlap.Count == 0,
                    $"segment {segment} of index {Py.Repr(index)} returned {KeysRepr(overlap)}, which an " +
                    "earlier segment also returned; an item must appear in exactly one segment");
                union.UnionWith(keys);
            }

            if (union.SetEquals(want) || clock.Elapsed.TotalSeconds >= 60)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(
            union.SetEquals(want),
            $"index {Py.Repr(index)}'s {totalSegments} parallel-scan segments never converged to all " +
            $"{want.Count} items within 60s; the last pass covered {union.Count}, missing " +
            $"{KeysRepr(want.Except(union))}");

        Ensure(
            counts.Values.Sum() == union.Count,
            $"the per-segment Counts on index {Py.Repr(index)} are {CountsRepr(counts)}, totalling " +
            $"{counts.Values.Sum()}, expected {union.Count}");
        Ensure(
            perSegment.All(s => s.Value.Count == counts[s.Key]),
            $"a segment's Count on index {Py.Repr(index)} disagrees with the items it returned: counts " +
            $"{CountsRepr(counts)} against sizes {CountsRepr(perSegment.ToDictionary(s => s.Key, s => s.Value.Count))}");
        var sequential = await Count(ddb, name);
        Ensure(
            sequential == union.Count,
            $"a sequential strongly-consistent base-table scan counts {sequential} items while the " +
            $"parallel scan over index {Py.Repr(index)} covered {union.Count}; the two routes must agree");
    }

    private static string KeysRepr(IEnumerable<(string ContentId, string TaskId)> keys) =>
        "[" + string.Join(", ", keys.Order().Select(k => $"({Py.Repr(k.ContentId)}, {Py.Repr(k.TaskId)})")) + "]";

    private static string CountsRepr(Dictionary<int, int> counts) =>
        "{" + string.Join(", ", counts.Select(c => $"{c.Key}: {c.Value}")) + "}";
}
