// Translated from behavioral/dynamodb/check_ddb_sfa_limit_bounds_the_items_examined_before_the_attribute_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-limit-bounds-the-items-examined-before-the-attribute-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaLimitBoundsTheItemsExaminedBeforeTheAttributeFilter
{
    private const string Check = "ddb-sfa-limit-bounds-the-items-examined-before-the-attribute-filter";

    /// <summary>
    /// With Limit=2 each Scan page examines at most two items before the filter, so all six items are
    /// scanned and the three matches arrive across at least three pages: Limit caps ScannedCount, not Count.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-limit-bounds-the-items-examined-before-the-attribute-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "limit");
        await Seed(ctx, name);

        var got = await Scan(ddb, name, r =>
        {
            r.FilterExpression = "attribute_exists(#a)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
            r.Limit = 2;
        });
        var over = got.Pages.Where(p => p.Scanned > 2 || p.Count > p.Scanned).ToList();
        Ensure(
            over.Count == 0,
            $"pages {got.CountsRepr} (Count, ScannedCount): no page may examine more than Limit=2 " +
            "items or return more than it examined");
        Ensure(got.Scanned == All.Count, $"the pages examined {got.Scanned} items in total, expected {All.Count}");
        Ensure(
            got.Pages.Count >= 3,
            $"the scan finished in {got.Pages.Count} pages {got.CountsRepr}; six items under " +
            "Limit=2 need at least three");
        Ensure(
            Ids(got.Items).SequenceEqual(With) && got.Count == With.Count,
            $"the pages together returned {TupleRepr(Ids(got.Items))} (Count {got.Count}), expected " +
            $"{TupleRepr(With)}");
    }
}
