// Translated from behavioral/dynamodb/check_ddb_frc_empty_filter_expression_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-empty-filter-expression-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcEmptyFilterExpressionRejected
{
    private const string Check = "ddb-frc-empty-filter-expression-rejected";

    /// <summary>The empty expression, from a field so the SDK's analyzers don't refuse the literal.</summary>
    private static readonly string EmptyExpression = string.Empty;

    /// <summary>
    /// FilterExpression='' is refused ValidationException rather than treated as no filter.
    /// An emulator that treats the empty expression as absent returns all three items; real AWS
    /// refuses it. The control is the same request with the task's predicate.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-empty-filter-expression-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "emp");
        await Seed(ctx, name);
        var good = Ids((await ScanFiltered(ddb, name)).Items);
        Ensure(good.SequenceEqual(Match), $"the control scan returned {TupleRepr(good)}, expected {TupleRepr(Match)}");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = EmptyExpression,
            ConsistentRead = true,
        }));
        Ensure(
            code == "ValidationException",
            $"the empty FilterExpression was refused {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expectedMessage = "Invalid FilterExpression: The expression can not be empty;";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
    }
}
