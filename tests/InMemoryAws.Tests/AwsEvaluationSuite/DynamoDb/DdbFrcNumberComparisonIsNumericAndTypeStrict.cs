// Translated from behavioral/dynamodb/check_ddb_frc_number_comparison_is_numeric_and_type_strict.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-number-comparison-is-numeric-and-type-strict</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcNumberComparisonIsNumericAndTypeStrict
{
    private const string Check = "ddb-frc-number-comparison-is-numeric-and-type-strict";

    /// <summary>
    /// ResolvedAt &gt; 999 (N) matches both epochs and &gt; 1650000000 only item2, because N attributes
    /// compare numerically (lexicographically '1640995200' &lt; '999'); an S operand against an N
    /// attribute is simply false, matching nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-number-comparison-is-numeric-and-type-strict")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "num");
        await Seed(ctx, name);

        async Task<List<string>> Gt(AttributeValue value) => Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = "ResolvedAt > :v";
            r.ExpressionAttributeValues = Item((":v", value));
        })).Items);

        var small = await Gt(N("999"));
        Ensure(
            small.SequenceEqual(["item1", "item2"]),
            $"ResolvedAt > 999 returned {TupleRepr(small)}; numeric comparison selects both epochs, a lexicographic " +
            "one selects neither");
        var mid = await Gt(N("1650000000"));
        Ensure(mid.SequenceEqual(["item2"]), $"ResolvedAt > 1650000000 returned {TupleRepr(mid)}, expected ('item2',)");
        var zero = await Gt(N("0"));
        Ensure(zero.SequenceEqual(["item1", "item2"]), $"ResolvedAt > 0 returned {TupleRepr(zero)}, expected ('item1', 'item2')");
        var typed = await Gt(S("999"));
        Ensure(typed.Count == 0, $"ResolvedAt (N) > '999' (S) returned {TupleRepr(typed)}; a cross-type comparison is false");
    }
}
