// Translated from behavioral/dynamodb/check_ddb_frc_unused_expression_attribute_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-unused-expression-attribute-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcUnusedExpressionAttributeValueRejected
{
    private const string Check = "ddb-frc-unused-expression-attribute-value-rejected";

    /// <summary>
    /// Filtering on tag alone while still passing :zero is refused ValidationException.
    /// DynamoDB refuses a value placeholder the expression never references; an emulator that
    /// ignores extra values answers the two empty-tag items instead.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-unused-expression-attribute-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "unu");
        await Seed(ctx, name);
        var good = Ids((await ScanFiltered(ddb, name)).Items);
        Ensure(good.SequenceEqual(Match), $"the control scan returned {TupleRepr(good)}, expected {TupleRepr(Match)}");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = "tag = :empty_tag",
            ExpressionAttributeValues = Values(),
        }));
        Ensure(
            code == "ValidationException",
            $"the scan with an unused value was refused {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expected = "Value provided in ExpressionAttributeValues unused in expressions: keys: {:zero}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
    }
}
