// Translated from behavioral/dynamodb/check_ddb_sfa_contains_on_status_also_matches_inactive_unlike_equality.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-contains-on-status-also-matches-inactive-unlike-equality</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaContainsOnStatusAlsoMatchesInactiveUnlikeEquality
{
    private const string Check = "ddb-sfa-contains-on-status-also-matches-inactive-unlike-equality";

    /// <summary>
    /// contains(status, 'active') is a substring test that also selects 'inactive'; equality is whole-value and selects only 'active'.
    /// A status tally built on contains or begins_with instead of <c>=</c> miscounts, and a partial value never equals.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-contains-on-status-also-matches-inactive-unlike-equality")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sub");
        await Seed(ctx, name);

        async Task<List<string>> IdsOf(string expr, string value) => Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = expr;
            r.ExpressionAttributeNames = Names(("#a", Attr));
            r.ExpressionAttributeValues = Item((":v", S(value)));
        })).Items);

        static List<string> Derive(Func<string, bool> test) =>
            [.. SeedItems().Where(i => i.ContainsKey(Attr) && test(i[Attr].S)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

        var cases = new (string Expr, string Value, List<string> Want)[]
        {
            ("#a = :v", "active", Derive(s => s == "active")),
            ("contains(#a, :v)", "active", Derive(s => s.Contains("active", StringComparison.Ordinal))),
            ("begins_with(#a, :v)", "activ", Derive(s => s.StartsWith("activ", StringComparison.Ordinal))),
            ("#a = :v", "activ", Derive(s => s == "activ")),
        };
        var sizes = cases.Select(c => c.Want.Count).ToList();
        Ensure(sizes.SequenceEqual([2, 3, 2, 0]), $"the seed-derived expectations moved: {Py.Repr(sizes)}");
        foreach (var (expr, value, want) in cases)
        {
            var got = await IdsOf(expr, value);
            Ensure(got.SequenceEqual(want), $"{expr} with {Py.Repr(value)} returned {TupleRepr(got)}, expected {TupleRepr(want)}");
        }
    }
}
