// Translated from behavioral/dynamodb/check_ddb_sfa_legacy_scan_filter_not_null_and_null_match_the_expression_functions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-legacy-scan-filter-not-null-and-null-match-the-expression-functions</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaLegacyScanFilterNotNullAndNullMatchTheExpressionFunctions
{
    private const string Check = "ddb-sfa-legacy-scan-filter-not-null-and-null-match-the-expression-functions";

    /// <summary>The sparse Binary attribute, carried by the same items that carry <see cref="SfaEstate.Attr"/>.</summary>
    private const string TokenAttr = "token";

    /// <summary>NE counts an item lacking <c>status</c> as not equal to the probe, same as one whose value differs.</summary>
    private const string NeProbe = "active";

    /// <summary>Unlike NE, NOT_CONTAINS excludes an item lacking <c>status</c> rather than counting it a match.</summary>
    private const string ContainsProbe = "in";

    /// <summary>EQ and GT on the Binary attribute, derived from the raw bytes rather than typed.</summary>
    private static readonly byte[] EqProbe = [0x02];

    private static readonly byte[] GtProbe = [0x01];

    /// <summary>
    /// Every legacy comparison operator but BETWEEN and IN takes exactly one AttributeValueList
    /// element; AWS names the operator in the message, so NE's wrong-arity message is fixed here.
    /// </summary>
    private const string BadArityMessage =
        "One or more parameter values were invalid: Invalid number of argument(s) for the NE " +
        "ComparisonOperator";

    /// <summary>The family's seed with a <c>token</c> (B) on each item that carries <c>status</c>.</summary>
    private static Dictionary<string, AttributeValue>[] SeedWithTokens()
    {
        var items = SeedItems();
        byte next = 1;
        foreach (var item in items.Where(i => i.ContainsKey(Attr)))
        {
            item[TokenAttr] = B([next++]);
        }

        return items;
    }

    private static readonly IReadOnlyList<string> ExpectNe =
        [.. SeedWithTokens().Where(i => !(i.TryGetValue(Attr, out var v) && v.S == NeProbe)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    private static readonly IReadOnlyList<string> ExpectNotContains =
        [.. SeedWithTokens().Where(i => i.TryGetValue(Attr, out var v) && !v.S.Contains(ContainsProbe, StringComparison.Ordinal)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    private static readonly IReadOnlyList<string> ExpectEq =
        [.. SeedWithTokens().Where(i => i.TryGetValue(TokenAttr, out var v) && Bytes(v.B).AsSpan().SequenceEqual(EqProbe)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    private static readonly IReadOnlyList<string> ExpectGt =
        [.. SeedWithTokens().Where(i => (i.TryGetValue(TokenAttr, out var v) ? Bytes(v.B) : []).AsSpan().SequenceCompareTo(GtProbe) > 0).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Legacy ScanFilter NOT_NULL and NULL match attribute_exists and attribute_not_exists.
    /// NE counts a missing attribute as not equal to the probe; NOT_CONTAINS and a Binary-typed
    /// comparison instead need the attribute present. A wrong AttributeValueList size is rejected.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-legacy-scan-filter-not-null-and-null-match-the-expression-functions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "legacy");
        await Seed(ctx, name, SeedWithTokens());

        async Task<List<string>> Legacy(string attribute, ComparisonOperator op, params AttributeValue[] values) => Ids((await Scan(ddb, name, r =>
        {
            var condition = new Condition { ComparisonOperator = op };
            if (values.Length > 0)
            {
                condition.AttributeValueList = [.. values];
            }

            r.ScanFilter = new(StringComparer.Ordinal) { [attribute] = condition };
        })).Items);

        async Task<List<string>> Expression(string expression, string placeholder, string attribute, AttributeValue? value = null) => Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = expression;
            r.ExpressionAttributeNames = Names((placeholder, attribute));
            if (value is not null)
            {
                r.ExpressionAttributeValues = Item((":v", value));
            }
        })).Items);

        var notNull = await Legacy(Attr, ComparisonOperator.NOT_NULL);
        var nul = await Legacy(Attr, ComparisonOperator.NULL);
        var have = await Expression("attribute_exists(#a)", "#a", Attr);
        var lack = await Expression("attribute_not_exists(#a)", "#a", Attr);
        Ensure(
            notNull.SequenceEqual(have) && have.SequenceEqual(With),
            $"ScanFilter NOT_NULL returned {TupleRepr(notNull)} and attribute_exists {TupleRepr(have)}; both must be " +
            $"{TupleRepr(With)}");
        Ensure(
            nul.SequenceEqual(lack) && lack.SequenceEqual(Without),
            $"ScanFilter NULL returned {TupleRepr(nul)} and attribute_not_exists {TupleRepr(lack)}; both must be " +
            $"{TupleRepr(Without)}");

        var ne = await Legacy(Attr, ComparisonOperator.NE, S(NeProbe));
        var neExpr = await Expression("NOT (#a = :v)", "#a", Attr, S(NeProbe));
        Ensure(
            ne.SequenceEqual(neExpr) && neExpr.SequenceEqual(ExpectNe),
            $"ScanFilter NE returned {TupleRepr(ne)} and the negated-equality expression {TupleRepr(neExpr)}; both " +
            $"must be {TupleRepr(ExpectNe)}, counting an item missing {Py.Repr(Attr)} as not equal");

        var notContains = await Legacy(Attr, ComparisonOperator.NOT_CONTAINS, S(ContainsProbe));
        var notContainsExpr = await Expression("attribute_exists(#a) AND NOT contains(#a, :v)", "#a", Attr, S(ContainsProbe));
        Ensure(
            notContains.SequenceEqual(notContainsExpr) && notContainsExpr.SequenceEqual(ExpectNotContains),
            $"ScanFilter NOT_CONTAINS returned {TupleRepr(notContains)} and the exists-plus-negated-contains " +
            $"expression {TupleRepr(notContainsExpr)}; both must be {TupleRepr(ExpectNotContains)}, excluding " +
            $"every item missing {Py.Repr(Attr)}, unlike NE");

        var eq = await Legacy(TokenAttr, ComparisonOperator.EQ, B(EqProbe));
        var eqExpr = await Expression("#t = :v", "#t", TokenAttr, B(EqProbe));
        Ensure(
            eq.SequenceEqual(eqExpr) && eqExpr.SequenceEqual(ExpectEq),
            $"ScanFilter EQ on a Binary attribute returned {TupleRepr(eq)} and the equality expression " +
            $"{TupleRepr(eqExpr)}; both must be {TupleRepr(ExpectEq)}");

        var gt = await Legacy(TokenAttr, ComparisonOperator.GT, B(GtProbe));
        var gtExpr = await Expression("#t > :v", "#t", TokenAttr, B(GtProbe));
        Ensure(
            gt.SequenceEqual(gtExpr) && gtExpr.SequenceEqual(ExpectGt),
            $"ScanFilter GT on a Binary attribute returned {TupleRepr(gt)} and the greater-than expression " +
            $"{TupleRepr(gtExpr)}; both must be {TupleRepr(ExpectGt)}, ordering bytes as unsigned");

        // Break exactly one thing: NE takes exactly one AttributeValueList element, never two.
        var (badCode, badMsg) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            ScanFilter = new(StringComparer.Ordinal)
            {
                [Attr] = new Condition { ComparisonOperator = ComparisonOperator.NE, AttributeValueList = [S(NeProbe), S(NeProbe)] },
            },
        }));
        Ensure(
            badCode == "ValidationException",
            $"NE with two AttributeValueList elements was rejected with {Py.Repr(badCode)}, expected " +
            "ValidationException");
        Ensure(badMsg == BadArityMessage, $"expected message {Py.Repr(BadArityMessage)}, got {Py.Repr(badMsg)}");
        // The rejected request changes nothing: the well-formed NE scan still answers as before.
        var neAgain = await Legacy(Attr, ComparisonOperator.NE, S(NeProbe));
        Ensure(
            neAgain.SequenceEqual(ExpectNe),
            $"after the rejected malformed NE, the well-formed NE returned {TupleRepr(neAgain)}, expected " +
            $"{TupleRepr(ExpectNe)} unchanged");
    }
}
