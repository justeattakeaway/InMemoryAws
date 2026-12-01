// Translated from behavioral/dynamodb/check_ddb_frc_undefined_expression_attribute_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-undefined-expression-attribute-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcUndefinedExpressionAttributeValueRejected
{
    private const string Check = "ddb-frc-undefined-expression-attribute-value-rejected";

    /// <summary>
    /// Two undefined placeholders in an AND filter name only the first one in the message.
    /// DynamoDB stops at the first unresolved expression attribute value, not every undefined one.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-undefined-expression-attribute-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "und");
        await Seed(ctx, name);
        var good = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        Ensure(good.Count == Match.Count, $"the control count is {good.Count}, expected {Match.Count}");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = "tag = :missing_tag AND ResolvedAt > :missing_resolved",
            ExpressionAttributeValues = Item((":unused", S("x"))),
        }));
        Ensure(code == "ValidationException", $"the doubly undefined filter was refused {Py.Repr(code)}, expected ValidationException");
        const string expected =
            "Invalid FilterExpression: An expression attribute value used in expression is not " +
            "defined; attribute value: :missing_tag";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }
}
