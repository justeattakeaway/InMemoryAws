// Translated from behavioral/dynamodb/check_ddb_frc_parallel_scan_segments_paged_with_limit_one_resume_inside_their_own_segment.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-parallel-scan-segments-paged-with-limit-one-resume-inside-their-own-segment</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcParallelScanSegmentsPagedWithLimitOneResumeInsideTheirOwnSegment
{
    private const string Check = "ddb-frc-parallel-scan-segments-paged-with-limit-one-resume-inside-their-own-segment";

    /// <summary>
    /// A Limit=1 walk of each parallel-scan segment resumes inside that segment: it returns exactly the segment's items, one examined per page.
    /// A paged parallel worker relies on LastEvaluatedKey staying in its segment; the filtered Counts still sum to 2.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Scan.html#Scan.ParallelScan
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-parallel-scan-segments-paged-with-limit-one-resume-inside-their-own-segment")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "segpage");
        await Seed(ctx, name);

        var whole = new Dictionary<int, List<string>>();
        foreach (var s in new[] { 0, 1 })
        {
            whole[s] = Ids((await Scan(ddb, name, r =>
            {
                r.Segment = s;
                r.TotalSegments = 2;
            })).Items);
        }

        List<string> union = [.. whole[0].Concat(whole[1]).Order(StringComparer.Ordinal)];
        Ensure(
            union.SequenceEqual(All),
            $"the unpaged segments returned {{0: {TupleRepr(whole[0])}, 1: {TupleRepr(whole[1])}}}, expected each of {TupleRepr(All)} exactly once");

        var (count, scanned) = (0, 0);
        foreach (var s in new[] { 0, 1 })
        {
            var paged = await Scan(ddb, name, r =>
            {
                r.Segment = s;
                r.TotalSegments = 2;
                r.Limit = 1;
            });
            Ensure(
                Ids(paged.Items).SequenceEqual(whole[s]),
                $"segment {s} walked with Limit=1 returned {TupleRepr(Ids(paged.Items))}, expected its own " +
                $"{TupleRepr(whole[s])}; a resumed page must stay inside its segment");
            var over = paged.Pages.Where(p => p.Scanned > 1).ToList();
            Ensure(over.Count == 0, $"segment {s} pages examined more than Limit=1 items: {paged.PagesRepr}");
            var counted = await ScanFiltered(ddb, name, r =>
            {
                r.Segment = s;
                r.TotalSegments = 2;
                r.Limit = 1;
                r.Select = Select.COUNT;
            });
            count += counted.Count;
            scanned += counted.Scanned;
        }

        var seedCount = SeedItems().Length;
        Ensure(
            (count, scanned) == (Match.Count, seedCount),
            $"the Limit=1 filtered segment walks counted {count} of {scanned} examined, expected " +
            $"{Match.Count} of {seedCount}");
    }
}
