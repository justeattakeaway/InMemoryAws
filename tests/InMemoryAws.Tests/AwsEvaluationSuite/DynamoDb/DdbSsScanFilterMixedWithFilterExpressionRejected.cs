// Translated from behavioral/dynamodb/check_ddb_ss_scan_filter_mixed_with_filter_expression_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-scan-filter-mixed-with-filter-expression-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsScanFilterMixedWithFilterExpressionRejected
{
    private const string Check = "ddb-ss-scan-filter-mixed-with-filter-expression-rejected";

    /// <summary>
    /// Two legacy parameters (ScanFilter, ConditionalOperator) alongside FilterExpression is refused,
    /// naming every clashing parameter on both sides; staying in one dialect still filters the status column.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-scan-filter-mixed-with-filter-expression-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "mix");
        // ConditionalOperator is only legal with two or more ScanFilter conditions, so both conditions
        // are present here: the sole violation under test is the legacy/expression family mix.
        static Dictionary<string, Condition> TwoConditions() => new(StringComparer.Ordinal)
        {
            ["status"] = new Condition { AttributeValueList = [S("active")], ComparisonOperator = ComparisonOperator.EQ },
            ["category"] = new Condition { AttributeValueList = [S("premium")], ComparisonOperator = ComparisonOperator.EQ },
        };
        var error = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConditionalOperator = ConditionalOperator.AND,
            ScanFilter = TwoConditions(),
            FilterExpression = "#s = :a",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":a", S("active"))),
        }));
        const string expected =
            "Can not use both expression and non-expression parameters in the same request: " +
            "Non-expression parameters: {ScanFilter, ConditionalOperator} Expression parameters: {FilterExpression}";
        Ensure(
            error == ("ValidationException", expected),
            $"the mixed request raised {ErrorRepr(error)}, expected {ErrorRepr(("ValidationException", expected))}");
        var legacy = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            ConsistentRead = true,
            ConditionalOperator = ConditionalOperator.AND,
            ScanFilter = TwoConditions(),
        });
        var want = Rows.Count(r => r.Status == "active" && r.Category == "premium");
        Ensure(legacy.Count == want, $"the ScanFilter+ConditionalOperator-only control matched {legacy.Count}, expected {want}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
