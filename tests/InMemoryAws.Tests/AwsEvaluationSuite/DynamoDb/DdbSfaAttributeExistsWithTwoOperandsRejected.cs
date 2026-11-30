// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_exists_with_two_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-exists-with-two-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeExistsWithTwoOperandsRejected
{
    private const string Check = "ddb-sfa-attribute-exists-with-two-operands-rejected";

    /// <summary>
    /// attribute_exists(#a, #a) with two operands is refused ValidationException.
    /// The arity rule is the parser's; an emulator that evaluates only the first operand serves the
    /// exists answer to a malformed call.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-exists-with-two-operands-rejected")]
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

        // Break exactly one thing.
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            FilterExpression = "attribute_exists(#a, #a)",
            ExpressionAttributeNames = Names(("#a", Attr)),
        }));
        Ensure(code == "ValidationException", $"the malformed scan was refused with {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expected =
            "Invalid FilterExpression: Incorrect number of operands for operator or function; " +
            "operator or function: attribute_exists, number of operands: 2";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        // A rejected read changes nothing: the table still answers the control exactly as before.
        var again = await ScanExists(ddb, name);
        Ensure(
            Ids(again.Items).SequenceEqual(With) && again.Scanned == All.Count,
            $"after the rejection the control scan returned {TupleRepr(Ids(again.Items))} over " +
            $"{again.Scanned} examined items, expected {TupleRepr(With)} over {All.Count}");
    }
}
