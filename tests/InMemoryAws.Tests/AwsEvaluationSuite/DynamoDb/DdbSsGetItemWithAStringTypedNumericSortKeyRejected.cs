// Translated from behavioral/dynamodb/check_ddb_ss_get_item_with_a_string_typed_numeric_sort_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-get-item-with-a-string-typed-numeric-sort-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsGetItemWithAStringTypedNumericSortKeyRejected
{
    private const string Check = "ddb-ss-get-item-with-a-string-typed-numeric-sort-key-rejected";

    /// <summary>
    /// GetItem naming the N-typed sort key with an S value is rejected; the N-typed key resolves the record.
    /// The sort key is declared N: a key element of the wrong type is a schema mismatch, not a miss, so
    /// real DynamoDB rejects it rather than returning an empty Item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-get-item-with-a-string-typed-numeric-sort-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "kty");
        var error = await Error(() => ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("id", S("user-001")), ("timestamp", S("1700000000"))),
        }));
        const string expected = "The provided key element does not match the schema";
        Ensure(
            error == ("ValidationException", expected),
            $"the request raised {Py.Repr(error.Code)} ({Py.Repr(error.Message)}), expected ('ValidationException', {Py.Repr(expected)})");
        var ok = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("id", S("user-001")), ("timestamp", N("1700000000"))),
            ConsistentRead = true,
        });
        Ensure(
            ok.Item is not null && ok.Item.TryGetValue("id", out var id) && Py.Equal(id, S("user-001")),
            $"the N-typed key returned {Py.Repr(ok.Item)}, expected user-001's record");
        // The effect is absent and the table answers a legal request: the positive control.
        var control = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true });
        Ensure(control.Count == Rows.Count, $"the positive control counted {control.Count}, expected {Rows.Count}");
    }
}
