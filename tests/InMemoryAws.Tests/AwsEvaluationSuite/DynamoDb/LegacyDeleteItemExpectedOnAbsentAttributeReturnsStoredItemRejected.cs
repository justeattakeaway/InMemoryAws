// Translated from behavioral/dynamodb/check_legacy_delete_item_expected_on_absent_attribute_returns_stored_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.legacy-delete-item-expected-on-absent-attribute-returns-stored-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LegacyDeleteItemExpectedOnAbsentAttributeReturnsStoredItemRejected
{
    private const string Check = "legacy-delete-item-expected-on-absent-attribute-returns-stored-item-rejected";

    /// <summary>
    /// A DeleteItem whose legacy Expected names an attribute the item lacks is refused, returns the
    /// whole stored item under ALL_OLD, and the item survives until an Expected that matches.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.legacy-delete-item-expected-on-absent-attribute-returns-stored-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbdx-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("shelf", KeyType.HASH), new KeySchemaElement("slot", KeyType.RANGE)],
            AttributeDefinitions = [new AttributeDefinition("shelf", ScalarAttributeType.S), new AttributeDefinition("slot", ScalarAttributeType.N)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("shelf", S("B7")), ("slot", N("12")));
        var row = Item(("shelf", S("B7")), ("slot", N("12")), ("label", S("spare fuses")), ("tags", SS("red", "small")));
        await ddb.PutItemAsync(table, row);

        Dictionary<string, ExpectedAttributeValue> Expected(string name, string value) => new(StringComparer.Ordinal)
        {
            [name] = new ExpectedAttributeValue { Value = S(value) },
        };

        var err = await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table,
                Key = key,
                Expected = Expected("checkedOutBy", "Richard Roe"),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            answer => $"expected a refusal, the delete returned {answer}");
        var pair = err.CodeAndMessage();
        Ensure(pair == ConditionFailed, $"Expected on a missing attribute gave {Py.Repr(pair)}, wanted {Py.Repr(ConditionFailed)}");
        Ensure(
            Py.Equal(WithSortedSets(err.OldItem()), WithSortedSets(row)),
            $"the refusal's ALL_OLD item was {Py.Repr(err.OldItem())}, expected {Py.Repr(row)}");

        var still = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(WithSortedSets(still), WithSortedSets(row)), $"the refused delete altered or removed the item: {Py.Repr(still)}");

        var gone = await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table,
            Key = key,
            Expected = Expected("label", "spare fuses"),
            ReturnValues = ReturnValue.ALL_OLD,
        });
        Ensure(
            Py.Equal(WithSortedSets(gone.Attributes), WithSortedSets(row)),
            $"the matching delete returned ALL_OLD {Py.Repr(gone.Attributes)}, expected {Py.Repr(row)}");
        var left = await ddb.ConsistentItem(table, key);
        Ensure(left is null, $"the item is still readable after the matching delete: {Py.Repr(left)}");

        err = await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table,
                Key = key,
                Expected = Expected("label", "spare fuses"),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            answer => $"expected a refusal, the delete returned {answer}");
        pair = err.CodeAndMessage();
        Ensure(pair == ConditionFailed, $"Expected against the deleted item gave {Py.Repr(pair)}, wanted {Py.Repr(ConditionFailed)}");
        Ensure(err.OldItem() is null, $"a refusal on an absent item returned Item {Py.Repr(err.OldItem())}");
    }
}
