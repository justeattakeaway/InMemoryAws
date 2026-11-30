// Translated from behavioral/dynamodb/check_ddb_frc_absent_null_and_string_typed_values_never_satisfy_the_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-absent-null-and-string-typed-values-never-satisfy-the-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcAbsentNullAndStringTypedValuesNeverSatisfyTheFilter
{
    private const string Check = "ddb-frc-absent-null-and-string-typed-values-never-satisfy-the-filter";

    /// <summary>
    /// Items with no tag, a NULL tag, or a string-typed ResolvedAt are scanned (ScannedCount 6) but
    /// never match tag = '' AND ResolvedAt &gt; 0; tag &lt;&gt; '' does match the missing and NULL tags.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-absent-null-and-string-typed-values-never-satisfy-the-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "abs");
        var near = new[]
        {
            Item(("id", S("near-absent")), ("ResolvedAt", N("5"))),
            Item(("id", S("near-null")), ("tag", Null()), ("ResolvedAt", N("5"))),
            Item(("id", S("near-string")), ("tag", S("")), ("ResolvedAt", S("1640995200"))),
        };
        var seedCount = SeedItems().Length;
        await Seed(ctx, name, [.. SeedItems(), .. near]);
        var res = await ScanFiltered(ddb, name);
        Ensure(res.Scanned == seedCount + near.Length, $"ScannedCount is {res.Scanned}, expected {seedCount + near.Length}");
        Ensure(
            Ids(res.Items).SequenceEqual(Match),
            $"the predicate returned {TupleRepr(Ids(res.Items))} over the near-miss items, expected only {TupleRepr(Match)}");
        var ne = await Scan(ddb, name, r =>
        {
            r.FilterExpression = "tag <> :e";
            r.ExpressionAttributeValues = Item((":e", S("")));
        });
        Ensure(
            Ids(ne.Items).SequenceEqual(["item3", "near-absent", "near-null"]),
            $"tag <> '' returned {TupleRepr(Ids(ne.Items))}; a missing or NULL tag is not equal to ''");
    }
}
