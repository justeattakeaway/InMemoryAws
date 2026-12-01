// Translated from behavioral/dynamodb/check_ddb_sfa_partiql_is_missing_and_is_not_missing_split_the_sparse_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-partiql-is-missing-and-is-not-missing-split-the-sparse-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaPartiqlIsMissingAndIsNotMissingSplitTheSparseAttribute
{
    private const string Check = "ddb-sfa-partiql-is-missing-and-is-not-missing-split-the-sparse-attribute";

    /// <summary>
    /// PartiQL <c>IS NOT MISSING</c> and <c>IS MISSING</c> split the items on the sparse attribute.
    /// IS NOT MISSING returns the same ids as attribute_exists; IS MISSING returns the rest.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-partiql-is-missing-and-is-not-missing-split-the-sparse-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "pqmiss");
        await Seed(ctx, name);

        var present = await PartiQLIds(ddb, name, "\"status\" IS NOT MISSING");
        var missing = await PartiQLIds(ddb, name, "\"status\" IS MISSING");
        var have = Ids((await ScanExists(ddb, name)).Items);
        Ensure(
            present.SequenceEqual(have) && have.SequenceEqual(With),
            $"IS NOT MISSING returned {TupleRepr(present)} and attribute_exists {TupleRepr(have)}; both must be {TupleRepr(With)}");
        Ensure(missing.SequenceEqual(Without), $"IS MISSING returned {TupleRepr(missing)}, expected {TupleRepr(Without)}");
    }
}
