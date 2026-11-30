// Translated from behavioral/dynamodb/check_ddb_gsi_query_on_numeric_index_key_with_a_string_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-query-on-numeric-index-key-with-a-string-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiQueryOnNumericIndexKeyWithAStringValueRejected
{
    private const string Check = "ddb-gsi-query-on-numeric-index-key-with-a-string-value-rejected";

    private const string TypeMismatchMessage =
        "One or more parameter values were invalid: Condition parameter type does not match schema type";

    /// <summary>
    /// A query supplying an S value for the index's N partition key is refused; the same value as an N succeeds.
    /// The condition's value type is checked against the index key's declared type, not coerced.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-query-on-numeric-index-key-with-a-string-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-type-");
        await Seed(ctx, name);
        var created = Records[0].CreationTime.ToString(CultureInfo.InvariantCulture);

        var (code, message) = await Error(() => ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "CreationTime",
            KeyConditionExpression = "CreationTime = :when",
            ExpressionAttributeValues = Item((":when", S(created))),
        }));
        Ensure(code == "ValidationException", $"a string value for the numeric index key raised {Py.Repr(code)}, expected 'ValidationException'");
        Ensure(
            message == TypeMismatchMessage,
            $"a string value for the numeric index key raised message {Py.Repr(message)}, expected " +
            $"{Py.Repr(TypeMismatchMessage)}");

        // The effect is absent: the base table is untouched by a rejected read.
        var count = await Count(ddb, name);
        Ensure(count == Records.Count, $"the table holds {count} items after the rejected query, expected {Records.Count}");

        // The positive control: the SAME value typed as N resolves the item.
        var arrived = await PollIndexCount(ddb, name, "CreationTime", Records.Count);
        Ensure(arrived == Records.Count, $"the index held {arrived} of {Records.Count} items, so the control below cannot run");
        var ok = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "CreationTime",
            KeyConditionExpression = "CreationTime = :when",
            ExpressionAttributeValues = Item((":when", N(created))),
        });
        Ensure(
            ok.Count == 1,
            $"the correctly typed control query returned {Py.Repr(ok.Count)} items, expected 1 -- the value " +
            "is right, only its type was not");
        Ensure(
            ok.Items[0]["ContentId"].S == Records[0].ContentId,
            $"the control resolved {Py.Repr(ok.Items[0]["ContentId"].S)}, expected {Py.Repr(Records[0].ContentId)}");
    }
}
