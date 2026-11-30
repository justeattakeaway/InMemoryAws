// Translated from behavioral/dynamodb/check_ddb_ss_unused_expression_attribute_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-unused-expression-attribute-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsUnusedExpressionAttributeNameRejected
{
    private const string Check = "ddb-ss-unused-expression-attribute-name-rejected";

    /// <summary>
    /// An ExpressionAttributeNames entry no expression references is rejected; the same alias, used by the projection, is accepted.
    /// DynamoDB validates substitution names against the whole request, not only ProjectionExpression, so dropping the projected reference while keeping its name entry is refused, not ignored.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-unused-expression-attribute-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "unam");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ProjectionExpression = "id",
            ExpressionAttributeNames = Names(("#s", "status")),
        }));
        Ensure(code == "ValidationException", $"the request raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
        const string expectedMessage = "Value provided in ExpressionAttributeNames unused in expressions: keys: {#s}";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        var ok = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ProjectionExpression = "id, #s",
            ExpressionAttributeNames = Names(("#s", "status")),
            ConsistentRead = true,
        });
        var shapes = ok.Items.Select(i => i.Keys.Order(StringComparer.Ordinal).ToList()).ToList();
        Ensure(
            shapes.Count == Rows.Count && shapes.All(s => s.SequenceEqual(["id", "status"])),
            $"the used-alias control returned {Py.Repr(shapes)}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
