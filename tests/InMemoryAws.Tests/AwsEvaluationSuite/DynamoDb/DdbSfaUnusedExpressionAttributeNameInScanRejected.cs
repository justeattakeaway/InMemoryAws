// Translated from behavioral/dynamodb/check_ddb_sfa_unused_expression_attribute_name_in_scan_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-unused-expression-attribute-name-in-scan-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaUnusedExpressionAttributeNameInScanRejected
{
    private const string Check = "ddb-sfa-unused-expression-attribute-name-in-scan-rejected";

    /// <summary>The empty FilterExpression (a field: the SDK's analyzers reject the literal).</summary>
    private static readonly string EmptyFilter = string.Empty;

    /// <summary>
    /// A Scan whose ExpressionAttributeNames has an entry the filter never uses is refused, and
    /// so is a Scan whose FilterExpression is the empty string.
    /// The ValidationException is a whole-request check; the control scan answers before and after.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-unused-expression-attribute-name-in-scan-rejected")]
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
            FilterExpression = "attribute_exists(#a)",
            ExpressionAttributeNames = Names(("#a", Attr), ("#b", "category")),
        }));
        Ensure(code == "ValidationException", $"the malformed scan was refused with {Py.Repr(code)} ({Py.Repr(message)}), expected ValidationException");
        const string expected = "Value provided in ExpressionAttributeNames unused in expressions: keys: {#b}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        // A rejected read changes nothing: the table still answers the control exactly as before.
        var again = await ScanExists(ddb, name);
        Ensure(
            Ids(again.Items).SequenceEqual(With) && again.Scanned == All.Count,
            $"after the rejection the control scan returned {TupleRepr(Ids(again.Items))} over " +
            $"{again.Scanned} examined items, expected {TupleRepr(With)} over {All.Count}");

        // An empty FilterExpression is a second, distinct way the whole-request check rejects a
        // Scan before it ever reads an item.
        var (code2, message2) = await Error(() => ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ConsistentRead = true,
            FilterExpression = EmptyFilter,
        }));
        Ensure(
            code2 == "ValidationException",
            $"the empty-FilterExpression scan was refused with {Py.Repr(code2)} ({Py.Repr(message2)}), " +
            "expected ValidationException");
        const string expected2 = "Invalid FilterExpression: The expression can not be empty;";
        Ensure(message2 == expected2, $"expected message {Py.Repr(expected2)}, got {Py.Repr(message2)}");
        var onceMore = await ScanExists(ddb, name);
        Ensure(
            Ids(onceMore.Items).SequenceEqual(With) && onceMore.Scanned == All.Count,
            "after the empty-FilterExpression rejection the control scan returned " +
            $"{TupleRepr(Ids(onceMore.Items))} over {onceMore.Scanned} examined items, " +
            $"expected {TupleRepr(With)} over {All.Count}");
    }
}
