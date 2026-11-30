// Translated from behavioral/dynamodb/check_ddb_frc_fractional_and_negative_resolved_at_compare_numerically.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-fractional-and-negative-resolved-at-compare-numerically</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcFractionalAndNegativeResolvedAtCompareNumerically
{
    private const string Check = "ddb-frc-fractional-and-negative-resolved-at-compare-numerically";

    /// <summary>
    /// With an empty tag, ResolvedAt 0.5 satisfies ResolvedAt &gt; 0 and -1 does not: the comparison is
    /// numeric, so Count rises from 2 to exactly 3.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-fractional-and-negative-resolved-at-compare-numerically")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "frac");
        var extra = new[]
        {
            Item(("id", S("frac-half")), ("tag", S("")), ("ResolvedAt", N("0.5"))),
            Item(("id", S("frac-neg")), ("tag", S("")), ("ResolvedAt", N("-1"))),
        };
        await Seed(ctx, name, [.. SeedItems(), .. extra]);
        var res = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        Ensure(res.Count == Match.Count + 1, $"Count is {res.Count}, expected {Match.Count + 1}");
        var full = Ids((await ScanFiltered(ddb, name)).Items);
        List<string> want = [.. Match.Append("frac-half").Order(StringComparer.Ordinal)];
        Ensure(full.SequenceEqual(want), $"the predicate returned {TupleRepr(full)}; 0.5 > 0 and -1 is not");
    }
}
