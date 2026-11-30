// Translated from behavioral/dynamodb/check_ddb_frc_specific_attributes_without_a_projection_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-specific-attributes-without-a-projection-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcSpecificAttributesWithoutAProjectionRejected
{
    private const string Check = "ddb-frc-specific-attributes-without-a-projection-rejected";

    /// <summary>
    /// Scan with Select=SPECIFIC_ATTRIBUTES and a FilterExpression but no ProjectionExpression is
    /// refused with the exact ValidationException message; the identical call WITH a projection
    /// succeeds, filters first, and returns only the projected attribute.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-specific-attributes-without-a-projection-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "spec");
        await Seed(ctx, name);
        var good = await ScanFiltered(ddb, name, r =>
        {
            r.Select = Select.SPECIFIC_ATTRIBUTES;
            r.ProjectionExpression = "id";
        });
        Ensure(Ids(good.Items).SequenceEqual(Match), $"the control scan returned {TupleRepr(Ids(good.Items))}, expected {TupleRepr(Match)}");
        var shapes = good.Items.Select(i => i.Keys.Order(StringComparer.Ordinal).ToList()).ToList();
        Ensure(
            shapes.Count == Match.Count && shapes.All(s => s.SequenceEqual(["id"])),
            $"the projected control returned attributes {Py.Repr(shapes)}");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = Filter,
            ExpressionAttributeValues = Values(),
            Select = Select.SPECIFIC_ATTRIBUTES,
        }));
        Ensure(
            code == "ValidationException",
            $"SPECIFIC_ATTRIBUTES without a projection was refused {Py.Repr(code)}, expected ValidationException");
        Ensure(
            message ==
            "1 validation error detected: Must specify the AttributesToGet or ProjectionExpression " +
            "when choosing to get SPECIFIC_ATTRIBUTES",
            $"expected AWS's exact ValidationException message, got {Py.Repr(message)}");
    }
}
