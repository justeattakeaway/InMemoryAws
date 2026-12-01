// Translated from behavioral/dynamodb/check_ddb_gsi_scan_total_segments_above_one_million_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-scan-total-segments-above-one-million-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiScanTotalSegmentsAboveOneMillionRejected
{
    private const string Check = "ddb-gsi-scan-total-segments-above-one-million-rejected";

    private const int MaxTotalSegments = 1000000;

    private static readonly string OverExpected =
        "1 validation error detected: Value at 'TotalSegments' failed to satisfy constraint: " +
        $"Member must have value less than or equal to {MaxTotalSegments}";

    /// <summary>One above the maximum, from a field so the SDK's analyzers don't refuse the literal.</summary>
    private static readonly int OverMax = MaxTotalSegments + 1;

    /// <summary>
    /// Scan with TotalSegments one above the documented 1,000,000 maximum is refused, while exactly 1,000,000 is accepted.
    /// A target that accepts any segment count hides a caller's misconfigured parallel scan.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_Scan.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-scan-total-segments-above-one-million-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-segmax-");
        await Seed(ctx, name);
        var want = Records.Select(r => (r.ContentId, r.TaskId)).ToHashSet();

        var single = Keys(await ddb.ScanAsync(new ScanRequest { TableName = name, Segment = 0, TotalSegments = 1, ConsistentRead = true }));
        Ensure(single.SetEquals(want), $"TotalSegments=1 returned {single.Count} of {want.Count} items; one segment is the whole table");
        var top = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Segment = MaxTotalSegments - 1,
            TotalSegments = MaxTotalSegments,
            ConsistentRead = true,
        });
        Ensure(
            Keys(top).IsSubsetOf(want) && top.Count == (top.Items?.Count ?? 0),
            $"the last segment of {MaxTotalSegments} returned Count {Py.Repr(top.Count)} with " +
            $"{top.Items?.Count ?? 0} items, expected a subset of the seeded keys");

        var got = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Segment = 0,
            TotalSegments = OverMax,
            ConsistentRead = true,
        }));
        Ensure(
            got == ("ValidationException", OverExpected),
            $"TotalSegments={MaxTotalSegments + 1} answered {ErrorRepr(got)}, expected " +
            $"{ErrorRepr(("ValidationException", OverExpected))}");

        var again = Keys(await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Segment = 0,
            TotalSegments = MaxTotalSegments,
            ConsistentRead = true,
        }));
        Ensure(again.IsSubsetOf(want), $"segment 0 of {MaxTotalSegments} returned keys outside the table: {Py.Repr(again.Select(k => new[] { k.Item1, k.Item2 }))}");
    }

    private static HashSet<(string, string)> Keys(ScanResponse page) =>
        (page.Items ?? []).Select(i => (i["ContentId"].S, i["TaskId"].S)).ToHashSet();
}
