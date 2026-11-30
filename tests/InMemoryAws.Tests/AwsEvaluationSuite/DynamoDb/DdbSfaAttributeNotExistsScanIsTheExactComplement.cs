// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_not_exists_scan_is_the_exact_complement.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-not-exists-scan-is-the-exact-complement</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeNotExistsScanIsTheExactComplement
{
    private const string Check = "ddb-sfa-attribute-not-exists-scan-is-the-exact-complement";

    /// <summary>
    /// attribute_not_exists(#a) and NOT attribute_exists(#a) both return exactly the complement of
    /// attribute_exists(#a): the exists and not-exists sets are disjoint, together cover the table,
    /// and the negated function reaches the same set as the dedicated one.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-not-exists-scan-is-the-exact-complement")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "notexists");
        await Seed(ctx, name);

        async Task<List<string>> Filtered(string expression) => Ids((await Scan(ddb, name, r =>
        {
            r.FilterExpression = expression;
            r.ExpressionAttributeNames = Names(("#a", Attr));
        })).Items);

        var have = await Filtered("attribute_exists(#a)");
        var lack = await Filtered("attribute_not_exists(#a)");
        var negated = await Filtered("NOT attribute_exists(#a)");
        Ensure(have.SequenceEqual(With), $"attribute_exists returned {TupleRepr(have)}, expected {TupleRepr(With)}");
        Ensure(lack.SequenceEqual(Without), $"attribute_not_exists returned {TupleRepr(lack)}, expected {TupleRepr(Without)}");
        Ensure(
            !have.Intersect(lack).Any(),
            $"{Py.Repr(have.Intersect(lack).Order(StringComparer.Ordinal))} matched both attribute_exists and attribute_not_exists");
        Ensure(
            have.Concat(lack).Order(StringComparer.Ordinal).SequenceEqual(All),
            $"exists {TupleRepr(have)} and not-exists {TupleRepr(lack)} together do not cover the table {TupleRepr(All)}");
        Ensure(negated.SequenceEqual(lack), $"NOT attribute_exists returned {TupleRepr(negated)}, attribute_not_exists returned {TupleRepr(lack)}");
    }
}
