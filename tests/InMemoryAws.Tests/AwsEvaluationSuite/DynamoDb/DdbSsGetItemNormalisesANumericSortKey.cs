// Translated from behavioral/dynamodb/check_ddb_ss_get_item_normalises_a_numeric_sort_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-get-item-normalises-a-numeric-sort-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsGetItemNormalisesANumericSortKey
{
    private const string Check = "ddb-ss-get-item-normalises-a-numeric-sort-key";

    /// <summary>
    /// GetItem with the sort key spelled <c>1700000000.0</c> resolves the record stored under <c>1700000000</c>.
    /// An N value is a number, not a string, so two spellings of one number are the same key; a store
    /// keyed on the literal string misses it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-get-item-normalises-a-numeric-sort-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "norm");
        static Dictionary<string, AttributeValue> Key(string stamp) => Item(("id", S("user-001")), ("timestamp", N(stamp)));
        var canonical = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Key("1700000000"), ConsistentRead = true });
        Ensure(
            canonical.Item is not null && canonical.Item.TryGetValue("status", out var status) && Py.Equal(status, S("active")),
            $"the canonical key returned {Py.Repr(canonical.Item)}, expected user-001's record");
        var spelled = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Key("1700000000.0"), ConsistentRead = true });
        Ensure(
            Py.Equal(spelled.Item, canonical.Item),
            $"the key spelled 1700000000.0 returned {Py.Repr(spelled.Item)}, expected the same record " +
            "as the canonical spelling");
        Ensure(
            Py.Equal(spelled.Item["timestamp"], N("1700000000")),
            $"the stored sort key came back as {Py.Repr(spelled.Item["timestamp"])}, expected the " +
            "normalised N '1700000000'");
    }
}
