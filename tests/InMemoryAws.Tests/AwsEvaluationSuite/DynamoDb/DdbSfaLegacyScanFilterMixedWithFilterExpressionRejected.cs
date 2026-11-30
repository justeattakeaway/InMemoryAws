// Translated from behavioral/dynamodb/check_ddb_sfa_legacy_scan_filter_mixed_with_filter_expression_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-legacy-scan-filter-mixed-with-filter-expression-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaLegacyScanFilterMixedWithFilterExpressionRejected
{
    private const string Check = "ddb-sfa-legacy-scan-filter-mixed-with-filter-expression-rejected";

    /// <summary>
    /// A Scan carrying both ScanFilter NOT_NULL and a FilterExpression is refused.
    /// The two dialects are mutually exclusive per request (ValidationException); the control
    /// scan answers the same before and after.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-legacy-scan-filter-mixed-with-filter-expression-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "neg");
        await Seed(ctx, name);

        // Positive control: the correctly formed request over the same table answers.
        var good = await ScanExists(ddb, name);
        Ensure(Ids(good.Items).SequenceEqual(With), $"the control attribute_exists scan returned {TupleRepr(Ids(good.Items))}, expected {TupleRepr(With)}");

        var (code, msg) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            ScanFilter = new(StringComparer.Ordinal) { [Attr] = new Condition { ComparisonOperator = ComparisonOperator.NOT_NULL } },
            FilterExpression = "attribute_exists(#a)",
            ExpressionAttributeNames = Names(("#a", Attr)),
        }));
        Ensure(code == "ValidationException", $"the malformed scan was refused with {Py.Repr(code)}, expected ValidationException");
        const string expected =
            "Can not use both expression and non-expression parameters in the same request: " +
            "Non-expression parameters: {ScanFilter} Expression parameters: {FilterExpression}";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        // A rejected read changes nothing: the table still answers the control exactly as before.
        var again = await ScanExists(ddb, name);
        Ensure(
            Ids(again.Items).SequenceEqual(With) && again.Scanned == All.Count,
            $"after the rejection the control scan returned {TupleRepr(Ids(again.Items))} over " +
            $"{again.Scanned} examined items, expected {TupleRepr(With)} over {All.Count}");
    }
}
