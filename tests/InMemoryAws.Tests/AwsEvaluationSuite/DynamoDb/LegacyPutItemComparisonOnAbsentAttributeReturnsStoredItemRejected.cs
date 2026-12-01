// Translated from behavioral/dynamodb/check_legacy_put_item_comparison_on_absent_attribute_returns_stored_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-put-item-comparison-on-absent-attribute-returns-stored-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyPutItemComparisonOnAbsentAttributeReturnsStoredItemRejected
{
    private const string Check = "legacy-put-item-comparison-on-absent-attribute-returns-stored-item-rejected";

    /// <summary>
    /// A PutItem whose legacy Expected compares an attribute the stored item lacks is refused with
    /// the stored item under ALL_OLD, keeps the old item, and an absent item returns no Item at all.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-put-item-comparison-on-absent-attribute-returns-stored-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbpx-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var old = Item(("sku", S("A-77")), ("qty", N("5")), ("bin", S("north")));
        await ddb.PutItemAsync(table, old);
        var replacement = Item(("sku", S("A-77")), ("qty", N("4")), ("rev", N("2")));
        Dictionary<string, ExpectedAttributeValue> On(string name, string value) => new(StringComparer.Ordinal)
        {
            [name] = new ExpectedAttributeValue { ComparisonOperator = ComparisonOperator.EQ, AttributeValueList = [N(value)] },
        };

        var exc = await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = replacement,
                Expected = On("rev", "1"),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            resp => $"the PutItem was expected to be refused but returned {resp}");
        var got = exc.CodeAndMessage();
        Ensure(got == ConditionFailed, $"EQ on an attribute the item lacks gave {Py.Repr(got)}");
        Ensure(Py.Equal(exc.OldItem(), old), $"ALL_OLD on the refusal returned {Py.Repr(exc.OldItem())}, expected {Py.Repr(old)}");
        var kept = await ddb.ConsistentItem(table, Item(("sku", old["sku"])));
        Ensure(Py.Equal(kept, old), $"the refused put replaced the item with {Py.Repr(kept)}");

        var fresh = Item(("sku", S("A-78")), ("qty", N("1")), ("rev", N("2")));
        exc = await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = fresh,
                Expected = On("rev", "1"),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            resp => $"the PutItem was expected to be refused but returned {resp}");
        got = exc.CodeAndMessage();
        Ensure(got == ConditionFailed, $"EQ against a key with no item gave {Py.Repr(got)}");
        Ensure(exc.OldItem() is null, $"a refusal for a key with no item returned Item {Py.Repr(exc.OldItem())}");
        var none = await ddb.ConsistentItem(table, Item(("sku", fresh["sku"])));
        Ensure(none is null, $"the refused put still created {Py.Repr(none)}");

        var put = await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = replacement,
            ReturnValues = ReturnValue.ALL_OLD,
            Expected = On("qty", "5"),
        });
        Ensure(Py.Equal(put.Attributes, old), $"the matching put returned ALL_OLD {Py.Repr(put.Attributes)}");
        var now = await ddb.ConsistentItem(table, Item(("sku", old["sku"])));
        Ensure(Py.Equal(now, replacement), $"after the matching put the item reads {Py.Repr(now)}, expected {Py.Repr(replacement)}");
    }
}
