// Translated from behavioral/dynamodb/check_ddb_frc_negated_filter_is_the_exact_complement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-negated-filter-is-the-exact-complement</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcNegatedFilterIsTheExactComplement
{
    private const string Check = "ddb-frc-negated-filter-is-the-exact-complement";

    /// <summary>
    /// NOT (predicate) and its De Morgan form both select exactly the items the predicate excludes,
    /// so the two scans are disjoint and together cover the table; this exercises NOT over a
    /// parenthesised AND, &lt;&gt;, &lt;= and OR.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-negated-filter-is-the-exact-complement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "not");
        await Seed(ctx, name);
        var pos = Ids((await ScanFiltered(ddb, name)).Items);
        var neg = Ids((await ScanFiltered(ddb, name, r => r.FilterExpression = $"NOT ({Filter})")).Items);
        var dm = Ids((await ScanFiltered(ddb, name, r => r.FilterExpression = "tag <> :empty_tag OR ResolvedAt <= :zero")).Items);
        Ensure(pos.SequenceEqual(Match), $"the predicate returned {TupleRepr(pos)}, expected {TupleRepr(Match)}");
        Ensure(neg.SequenceEqual(Rest), $"NOT (predicate) returned {TupleRepr(neg)}, expected {TupleRepr(Rest)}");
        Ensure(dm.SequenceEqual(Rest), $"the De Morgan form returned {TupleRepr(dm)}, expected {TupleRepr(Rest)}");
        List<string> cover = [.. pos.Concat(neg).Order(StringComparer.Ordinal)];
        Ensure(cover.SequenceEqual(All), $"predicate and complement cover {Py.Repr(cover)}, expected {TupleRepr(All)}");
    }
}
