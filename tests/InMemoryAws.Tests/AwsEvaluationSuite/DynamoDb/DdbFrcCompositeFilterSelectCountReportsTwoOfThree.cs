// Translated from behavioral/dynamodb/check_ddb_frc_composite_filter_select_count_reports_two_of_three.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-composite-filter-select-count-reports-two-of-three</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcCompositeFilterSelectCountReportsTwoOfThree
{
    private const string Check = "ddb-frc-composite-filter-select-count-reports-two-of-three";

    /// <summary>
    /// A Select=COUNT scan with a composite AND filter reports Count 2 over ScannedCount 3 and
    /// carries no Items key on any page, matching what the same filter returns from a full scan.
    /// Count and ScannedCount are evaluated per item after the read, not echoed from one envelope.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-composite-filter-select-count-reports-two-of-three")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "cnt");
        await Seed(ctx, name);
        var res = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        Ensure(
            res.Count == Match.Count && Match.Count == 2,
            $"Count is {res.Count}, expected {Match.Count} (the items {TupleRepr(Match)})");
        Ensure(
            res.Scanned == SeedItems().Length,
            $"ScannedCount is {res.Scanned}, expected all {SeedItems().Length} items examined");
        Ensure(res.Pages.All(p => !p.HasItems), $"a Select=COUNT page carried an Items key: pages {res.PagesRepr}");
        var full = Ids((await ScanFiltered(ddb, name)).Items);
        Ensure(
            full.SequenceEqual(Match),
            $"the same filter without Select=COUNT returned {TupleRepr(full)}, expected {TupleRepr(Match)}");
    }
}
