// Translated from behavioral/dynamodb/check_ddb_ss_attribute_type_with_an_unknown_type_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-attribute-type-with-an-unknown-type-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsAttributeTypeWithAnUnknownTypeNameRejected
{
    private const string Check = "ddb-ss-attribute-type-with-an-unknown-type-name-rejected";

    private static readonly HashSet<string> ValidTypes = new(StringComparer.Ordinal) { "S", "SS", "N", "NS", "B", "BS", "BOOL", "NULL", "L", "M" };

    /// <summary>
    /// attribute_type's type operand is matched case-sensitively against the ten type descriptors.
    /// A name outside that set -- including a lower- or mixed-case spelling of a real one -- is an
    /// invalid expression, not a predicate that is false everywhere; <c>N</c> is accepted and matches all five.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-attribute-type-with-an-unknown-type-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "atyp");

        async Task Rejected(string typeName)
        {
            var (code, message) = await Error(() => ddb.ScanAsync(new ScanRequest
            {
                TableName = name,
                Select = Select.COUNT,
                FilterExpression = "attribute_type(score, :t)",
                ExpressionAttributeValues = Item((":t", S(typeName))),
            }));
            message ??= string.Empty;
            Ensure(code == "ValidationException", $"{Py.Repr(typeName)} raised {Py.Repr(code)} ({Py.Repr(message)}), expected 'ValidationException'");
            var wantHead =
                $"Invalid FilterExpression: Invalid attribute type name found; type: {typeName}, " +
                "valid types: {";
            Ensure(
                message.StartsWith(wantHead, StringComparison.Ordinal) && message.EndsWith('}'),
                $"{Py.Repr(typeName)} raised message {Py.Repr(message)}, expected it wrapped by {Py.Repr(wantHead)} and '}}'");
            // The ten type names are fixed, but their listed order is not: two replays of the same
            // request returned them in different orders, so the set, not the string, is the invariant.
            Ensure(
                message[wantHead.Length..^1].Split(',').ToHashSet(StringComparer.Ordinal).SetEquals(ValidTypes),
                $"{Py.Repr(typeName)} raised message {Py.Repr(message)}, expected it to name exactly " +
                $"{Py.Repr(ValidTypes.Order(StringComparer.Ordinal).ToList())}");
        }

        await Rejected("XX");
        // "n" is a real type letter, lower-cased: the ten descriptors are matched case-sensitively, not
        // folded, so a real type name spelled wrong is refused exactly like a wholly unknown one.
        await Rejected("n");

        var ok = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            FilterExpression = "attribute_type(score, :t)",
            ExpressionAttributeValues = Item((":t", S("N"))),
            ConsistentRead = true,
        });
        Ensure(ok.Count == Rows.Count, $"attribute_type(score, N) matched {ok.Count}, expected {Rows.Count}");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
