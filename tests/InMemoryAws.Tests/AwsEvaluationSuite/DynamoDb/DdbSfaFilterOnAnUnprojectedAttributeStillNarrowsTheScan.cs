// Translated from behavioral/dynamodb/check_ddb_sfa_filter_on_an_unprojected_attribute_still_narrows_the_scan.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-filter-on-an-unprojected-attribute-still-narrows-the-scan</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaFilterOnAnUnprojectedAttributeStillNarrowsTheScan
{
    private const string Check = "ddb-sfa-filter-on-an-unprojected-attribute-still-narrows-the-scan";

    /// <summary>
    /// Filtering on <c>status</c> while projecting only <c>id</c> returns exactly the three matching items, each
    /// carrying <c>id</c> alone: the filter is evaluated on the full item before projection.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-filter-on-an-unprojected-attribute-still-narrows-the-scan")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "proj");
        await Seed(ctx, name);

        var got = await Scan(ddb, name, r =>
        {
            r.FilterExpression = "attribute_exists(#a)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
            r.ProjectionExpression = "id";
        });
        Ensure(Ids(got.Items).SequenceEqual(With), $"the projected filtered scan returned {TupleRepr(Ids(got.Items))}, expected {TupleRepr(With)}");
        var shapes = got.Items.Select(i => TupleRepr(i.Keys.Order(StringComparer.Ordinal))).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(
            shapes.SequenceEqual(["('id',)"]),
            $"the projected items carry attribute sets [{string.Join(", ", shapes)}], expected only ('id',)");
    }
}
