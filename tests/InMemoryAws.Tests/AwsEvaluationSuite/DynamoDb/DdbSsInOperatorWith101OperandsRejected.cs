// Translated from behavioral/dynamodb/check_ddb_ss_in_operator_with_101_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-in-operator-with-101-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsInOperatorWith101OperandsRejected
{
    private const string Check = "ddb-ss-in-operator-with-101-operands-rejected";

    /// <summary>
    /// An IN list of 101 operands is rejected; 100 operands is the accepted boundary and still matches.
    /// IN accepts at most 100 operands. The 100-operand control proves the boundary is the limit
    /// and not a general refusal of long IN lists.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-in-operator-with-101-operands-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "in101");
        const int operandCount = 101;
        var error = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            FilterExpression = "#s IN (" + string.Join(", ", Enumerable.Range(0, operandCount).Select(i => $":v{i}")) + ")",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Enumerable.Range(0, operandCount).ToDictionary(i => $":v{i}", i => S($"x{i}"), StringComparer.Ordinal),
        }));
        var expected = ("ValidationException", $"Invalid FilterExpression: The IN operator is provided with too many operands; number of operands: {operandCount}");
        Ensure(error == expected, $"the {operandCount}-operand IN raised {ErrorRepr(error)}, expected {ErrorRepr(expected)}");
        var vals = Enumerable.Range(0, 100).ToDictionary(i => $":v{i}", i => S(i == 0 ? "active" : $"x{i}"), StringComparer.Ordinal);
        var ok = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            ConsistentRead = true,
            FilterExpression = "#s IN (" + string.Join(", ", vals.Keys) + ")",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = vals,
        });
        var want = Rows.Count(r => r.Status == "active");
        Ensure(ok.Count == want, $"the 100-operand IN matched {ok.Count}, expected {want}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
