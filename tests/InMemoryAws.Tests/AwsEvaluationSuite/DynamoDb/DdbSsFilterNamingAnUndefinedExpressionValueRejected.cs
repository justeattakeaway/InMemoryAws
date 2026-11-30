// Translated from behavioral/dynamodb/check_ddb_ss_filter_naming_an_undefined_expression_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-filter-naming-an-undefined-expression-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsFilterNamingAnUndefinedExpressionValueRejected
{
    private const string Check = "ddb-ss-filter-naming-an-undefined-expression-value-rejected";

    /// <summary>
    /// A FilterExpression citing a placeholder absent from ExpressionAttributeValues is rejected.
    /// The defined placeholder filters correctly. Treating the missing value as NULL would
    /// return a misleading empty match.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-filter-naming-an-undefined-expression-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "undef");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = "#s = :missing",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":a", S("active"))),
        }));
        Ensure(code == "ValidationException", $"the request raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
        const string expected =
            "Invalid FilterExpression: An expression attribute value used in expression is not " +
            "defined; attribute value: :missing";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        var ok = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            FilterExpression = "#s = :a",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":a", S("active"))),
            ConsistentRead = true,
        });
        var want = Rows.Count(r => r.Status == "active");
        Ensure(ok.Count == want, $"the defined-placeholder filter matched {ok.Count}, expected {want}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
