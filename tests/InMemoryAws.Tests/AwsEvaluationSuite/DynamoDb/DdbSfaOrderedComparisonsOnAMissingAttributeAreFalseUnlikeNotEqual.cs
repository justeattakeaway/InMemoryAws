// Translated from behavioral/dynamodb/check_ddb_sfa_ordered_comparisons_on_a_missing_attribute_are_false_unlike_not_equal.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-ordered-comparisons-on-a-missing-attribute-are-false-unlike-not-equal</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaOrderedComparisonsOnAMissingAttributeAreFalseUnlikeNotEqual
{
    private const string Check = "ddb-sfa-ordered-comparisons-on-a-missing-attribute-are-false-unlike-not-equal";

    /// <summary>
    /// <c>#a &lt; :v OR #a &gt; :v</c> is false for items lacking the attribute, so it is not <c>&lt;&gt;</c>,
    /// and NOT over it selects them. A caller rewriting "not active" as a range test gets a different
    /// set over a sparse attribute.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-ordered-comparisons-on-a-missing-attribute-are-false-unlike-not-equal")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "ord");
        await Seed(ctx, name);

        async Task<List<string>> IdsOf(string expr) =>
            Ids((await Scan(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = Names(("#a", Attr));
                r.ExpressionAttributeValues = Item((":v", S("active")));
            })).Items);

        List<string> other = [.. SeedItems().Where(i => i.ContainsKey(Attr) && i[Attr].S != "active").Select(i => i["id"].S).Order(StringComparer.Ordinal)];
        List<string> active = [.. SeedItems().Where(i => i.ContainsKey(Attr) && i[Attr].S == "active").Select(i => i["id"].S).Order(StringComparer.Ordinal)];
        Ensure(
            other.SequenceEqual(["user-002"]) && active.Count == 2 && Without.Count == 3,
            $"the seed-derived expectations moved: {TupleRepr(other)} {TupleRepr(active)} {TupleRepr(Without)}");

        var ranged = await IdsOf("#a < :v OR #a > :v");
        Ensure(
            ranged.SequenceEqual(other),
            $"#a < 'active' OR #a > 'active' returned {TupleRepr(ranged)}, expected only {TupleRepr(other)}: an ordered " +
            "comparison against a missing attribute is false");
        var ne = await IdsOf("#a <> :v");
        List<string> wantNe = [.. other.Concat(Without).Order(StringComparer.Ordinal)];
        Ensure(ne.SequenceEqual(wantNe), $"#a <> 'active' returned {TupleRepr(ne)}, expected {TupleRepr(wantNe)}");
        var negated = await IdsOf("NOT (#a < :v OR #a > :v)");
        List<string> wantNegated = [.. active.Concat(Without).Order(StringComparer.Ordinal)];
        Ensure(
            negated.SequenceEqual(wantNegated),
            $"NOT (#a < 'active' OR #a > 'active') returned {TupleRepr(negated)}, expected the active items " +
            $"plus every item missing the attribute: {TupleRepr(wantNegated)}");
    }
}
