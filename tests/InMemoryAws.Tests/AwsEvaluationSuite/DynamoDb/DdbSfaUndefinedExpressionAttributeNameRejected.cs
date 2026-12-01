// Translated from behavioral/dynamodb/check_ddb_sfa_undefined_expression_attribute_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-undefined-expression-attribute-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaUndefinedExpressionAttributeNameRejected
{
    private const string Check = "ddb-sfa-undefined-expression-attribute-name-rejected";

    /// <summary>
    /// attribute_exists(#a) with no ExpressionAttributeNames is refused ValidationException naming
    /// the undefined placeholder; an emulator that resolves #a to the literal name instead returns a
    /// wrong empty answer.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-undefined-expression-attribute-name-rejected")]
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

        // Break exactly one thing: omit ExpressionAttributeNames, so #a is never defined.
        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            FilterExpression = "attribute_exists(#a)",
        }));
        Ensure(code == "ValidationException", $"the malformed scan was refused with {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expectedMessage =
            "Invalid FilterExpression: An expression attribute name used in the document path " +
            "is not defined; attribute name: #a";
        Ensure(message == expectedMessage, $"expected message {Py.Repr(expectedMessage)}, got {Py.Repr(message)}");
        // A rejected read changes nothing: the table still answers the control exactly as before.
        var again = await ScanExists(ddb, name);
        Ensure(
            Ids(again.Items).SequenceEqual(With) && again.Scanned == All.Count,
            $"after the rejection the control scan returned {TupleRepr(Ids(again.Items))} over " +
            $"{again.Scanned} examined items, expected {TupleRepr(With)} over {All.Count}");
    }
}
