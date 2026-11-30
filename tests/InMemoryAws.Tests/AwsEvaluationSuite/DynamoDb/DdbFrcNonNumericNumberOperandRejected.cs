// Translated from behavioral/dynamodb/check_ddb_frc_non_numeric_number_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-non-numeric-number-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcNonNumericNumberOperandRejected
{
    private const string Check = "ddb-frc-non-numeric-number-operand-rejected";

    /// <summary>
    /// An N operand of 'zero' (not a number) for the ResolvedAt bound is refused ValidationException.
    /// The N type is validated on the REQUEST side, before any item is compared: an emulator that
    /// lazily parses the operand returns zero items (or a 500) instead.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-non-numeric-number-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "nan");
        await Seed(ctx, name);
        var good = await ScanFiltered(ddb, name, r => r.Select = Select.COUNT);
        Ensure(good.Count == Match.Count, $"the control count is {good.Count}, expected {Match.Count}");
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = Filter,
            Select = Select.COUNT,
            ExpressionAttributeValues = Item((":empty_tag", S("")), (":zero", N("zero"))),
        }));
        Ensure(code == "ValidationException", $"the non-numeric N operand was refused {Py.Repr(code)}, expected ValidationException");
        Ensure(
            message == "The parameter cannot be converted to a numeric value: zero",
            $"expected AWS's exact ValidationException message, got {Py.Repr(message)}");
    }
}
