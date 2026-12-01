// Translated from behavioral/dynamodb/check_ddb_frc_limit_one_pages_sum_to_the_filtered_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-limit-one-pages-sum-to-the-filtered-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcLimitOnePagesSumToTheFilteredCount
{
    private const string Check = "ddb-frc-limit-one-pages-sum-to-the-filtered-count";

    /// <summary>
    /// With Limit=1 every page examines one item, and the per-page Counts sum to the filtered count.
    /// Limit bounds items EXAMINED, before the filter, so a page can report Count 0 and still carry a
    /// LastEvaluatedKey; the summed count across pages is the invariant a paginating caller relies on.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-limit-one-pages-sum-to-the-filtered-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "lim");
        await Seed(ctx, name);
        var seedCount = SeedItems().Length;
        var res = await ScanFiltered(ddb, name, r =>
        {
            r.Select = Select.COUNT;
            r.Limit = 1;
        });
        Ensure(res.Count == Match.Count, $"summed Count over Limit=1 pages is {res.Count}, expected {Match.Count}");
        Ensure(res.Scanned == seedCount, $"summed ScannedCount is {res.Scanned}, expected {seedCount}");
        var over = res.Pages.Where(p => p.Scanned > 1).ToList();
        Ensure(over.Count == 0, $"pages examined more than Limit=1 items: {res.PagesRepr}");
        Ensure(
            res.Pages.Count >= seedCount,
            $"only {res.Pages.Count} pages for {seedCount} items at Limit=1: {res.PagesRepr}");
    }
}
