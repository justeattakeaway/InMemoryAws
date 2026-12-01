// Translated from behavioral/dynamodb/check_ddb_sfa_misspelled_attribute_exists_function_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-misspelled-attribute-exists-function-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaMisspelledAttributeExistsFunctionRejected
{
    private const string Check = "ddb-sfa-misspelled-attribute-exists-function-rejected";

    /// <summary>
    /// attribute_exist(#a), an unknown function name, is refused ValidationException.
    /// A lenient parser treating the unknown call as false would return a plausible empty answer.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-misspelled-attribute-exists-function-rejected")]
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

        var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            FilterExpression = "attribute_exist(#a)",
            ExpressionAttributeNames = Names(("#a", Attr)),
        }));
        Ensure(code == "ValidationException", $"the malformed scan was refused with {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expected = "Invalid FilterExpression: Invalid function name; function: attribute_exist";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        // A rejected read changes nothing: the table still answers the control exactly as before.
        var again = await ScanExists(ddb, name);
        Ensure(
            Ids(again.Items).SequenceEqual(With) && again.Scanned == All.Count,
            $"after the rejection the control scan returned {TupleRepr(Ids(again.Items))} over " +
            $"{again.Scanned} examined items, expected {TupleRepr(With)} over {All.Count}");
    }
}
