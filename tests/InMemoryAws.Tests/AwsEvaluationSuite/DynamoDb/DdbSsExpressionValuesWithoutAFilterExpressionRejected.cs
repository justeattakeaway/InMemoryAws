// Translated from behavioral/dynamodb/check_ddb_ss_expression_values_without_a_filter_expression_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-expression-values-without-a-filter-expression-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsExpressionValuesWithoutAFilterExpressionRejected
{
    private const string Check = "ddb-ss-expression-values-without-a-filter-expression-rejected";

    /// <summary>
    /// ExpressionAttributeValues on a scan whose only expression is a projection is rejected; with a filter it is accepted.
    /// A ProjectionExpression cannot consume a value, so an unreferenced value entry is rejected the
    /// same way an unreferenced name entry is -- an emulator that accepts it silently returns the whole table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-expression-values-without-a-filter-expression-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "uval");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ProjectionExpression = "id",
            ExpressionAttributeValues = Item((":a", S("active"))),
        }));
        Ensure(code == "ValidationException", $"the request raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
        const string expectedMessage = "ExpressionAttributeValues can only be specified when using expressions";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        var ok = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ProjectionExpression = "id",
            FilterExpression = "#s = :a",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":a", S("active"))),
            ConsistentRead = true,
        });
        Ensure(
            Ids(ok.Items).SequenceEqual(IdsWhere(r => r.Status == "active")),
            $"the filtered control returned {ListRepr(Ids(ok.Items))}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
