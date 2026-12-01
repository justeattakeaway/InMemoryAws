// Translated from behavioral/dynamodb/check_ddb_ss_and_binds_tighter_than_or_in_filter_expressions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-and-binds-tighter-than-or-in-filter-expressions</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsAndBindsTighterThanOrInFilterExpressions
{
    private const string Check = "ddb-ss-and-binds-tighter-than-or-in-filter-expressions";

    /// <summary>
    /// In a FilterExpression AND binds tighter than OR: <c>A OR B AND C</c> keeps the suspended record while
    /// <c>(A OR B) AND C</c> keeps none; a compound AND over status and category is checked too.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-and-binds-tighter-than-or-in-filter-expressions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "prec");
        var names = Names(("#s", "status"));
        var vals = Item((":su", S("suspended")), (":p", S("pending")), (":n", N("80")));

        async Task<List<string>> IdsOf(string expr, Dictionary<string, string>? n = null, Dictionary<string, AttributeValue>? v = null) =>
            Ids((await ScanAll(ddb, name, r =>
            {
                r.FilterExpression = expr;
                r.ExpressionAttributeNames = n ?? names;
                r.ExpressionAttributeValues = v ?? vals;
            })).Items);

        var implicitParse = await IdsOf("#s = :su OR #s = :p AND score > :n");
        var want = IdsWhere(r => r.Status == "suspended" || (r.Status == "pending" && int.Parse(r.Score, System.Globalization.CultureInfo.InvariantCulture) > 80));
        Ensure(
            implicitParse.SequenceEqual(want) && want.SequenceEqual(["user-004"]),
            $"`A OR B AND C` returned {ListRepr(implicitParse)}, expected {ListRepr(want)} -- AND binds tighter than OR");
        var grouped = await IdsOf("(#s = :su OR #s = :p) AND score > :n");
        Ensure(grouped.Count == 0, $"`(A OR B) AND C` returned {ListRepr(grouped)}, expected no record");
        var both = await IdsOf(
            "#s = :a AND #c = :pr",
            Names(("#s", "status"), ("#c", "category")),
            Item((":a", S("active")), (":pr", S("premium"))));
        var wantBoth = IdsWhere(r => r.Status == "active" && r.Category == "premium");
        Ensure(both.SequenceEqual(wantBoth), $"status AND category returned {ListRepr(both)}, expected {ListRepr(wantBoth)}");
    }
}
