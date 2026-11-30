// Translated from behavioral/dynamodb/check_ddb_frc_between_is_inclusive_on_both_numeric_bounds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-between-is-inclusive-on-both-numeric-bounds</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcBetweenIsInclusiveOnBothNumericBounds
{
    private const string Check = "ddb-frc-between-is-inclusive-on-both-numeric-bounds";

    /// <summary>
    /// ResolvedAt BETWEEN the two seeded epochs selects both items (both bounds are inclusive), and
    /// a numeric range ending below the second epoch selects only the first.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-between-is-inclusive-on-both-numeric-bounds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "btw");
        await Seed(ctx, name);
        var epochs = SeedItems()
            .Select(i => long.Parse(i["ResolvedAt"].N, CultureInfo.InvariantCulture))
            .Where(n => n > 0)
            .Order()
            .ToList();
        var (lo, hi) = (epochs[0].ToString(CultureInfo.InvariantCulture), epochs[^1].ToString(CultureInfo.InvariantCulture));
        var exact = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "ResolvedAt BETWEEN :lo AND :hi";
            r.ExpressionAttributeValues = Item((":lo", N(lo)), (":hi", N(hi)));
        })).Items);
        Ensure(
            exact.SequenceEqual(["item1", "item2"]),
            $"BETWEEN {lo} AND {hi} returned {TupleRepr(exact)}; both bounds are inclusive");
        var narrow = Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "ResolvedAt BETWEEN :lo AND :hi";
            r.ExpressionAttributeValues = Item((":lo", N("1")), (":hi", N("1650000000")));
        })).Items);
        Ensure(narrow.SequenceEqual(["item1"]), $"BETWEEN 1 AND 1650000000 returned {TupleRepr(narrow)}, expected ('item1',)");
    }
}
