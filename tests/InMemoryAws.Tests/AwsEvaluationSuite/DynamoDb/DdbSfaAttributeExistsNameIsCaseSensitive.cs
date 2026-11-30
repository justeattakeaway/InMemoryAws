// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_exists_name_is_case_sensitive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-exists-name-is-case-sensitive</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeExistsNameIsCaseSensitive
{
    private const string Check = "ddb-sfa-attribute-exists-name-is-case-sensitive";

    /// <summary>
    /// attribute_exists resolves the attribute name case-sensitively: <c>Status</c> and <c>STATUS</c> match
    /// nothing while <c>status</c> matches three, even though ScannedCount still counts every item
    /// examined.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-exists-name-is-case-sensitive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "case");
        await Seed(ctx, name);

        var exact = Ids((await ScanExists(ddb, name)).Items);
        Ensure(exact.SequenceEqual(With), $"attribute_exists(status) returned {TupleRepr(exact)}, expected {TupleRepr(With)}");
        foreach (var spelling in new[] { "Status", "STATUS" })
        {
            var got = await Scan(ddb, name, r =>
            {
                r.FilterExpression = "attribute_exists(#a)";
                r.ExpressionAttributeNames = Names(("#a", spelling));
            });
            Ensure(
                got.Items.Count == 0 && got.Scanned == All.Count,
                $"attribute_exists({spelling}) returned {TupleRepr(Ids(got.Items))} over " +
                $"{got.Scanned} examined, expected nothing over {All.Count}");
        }
    }
}
