// Translated from behavioral/dynamodb/check_delete_item_missing_the_sort_key_rejected_and_item_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-missing-the-sort-key-rejected-and-item-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemMissingTheSortKeyRejectedAndItemKept
{
    private const string Check = "delete-item-missing-the-sort-key-rejected-and-item-kept";

    /// <summary>
    /// DeleteItem on a composite-key table needs both key attributes: without the sort key it
    /// is refused and the item survives; with the full key the item is removed.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-missing-the-sort-key-rejected-and-item-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-delkey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("device", ScalarAttributeType.S),
                new AttributeDefinition("reading_at", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("device", KeyType.HASH), new KeySchemaElement("reading_at", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.AwaitTableAndIndexesActive(table, 240, last => $"table still {Py.Repr(last == "NOT_VISIBLE" ? null : last)} after 240.0s", intervalSeconds: 2);

        var item = Item(("device", S("therm-9")), ("reading_at", S("t0815")), ("celsius", N("21.5")));
        await ddb.PutItemAsync(table, item);
        var key = Item(("device", S("therm-9")), ("reading_at", S("t0815")));
        var present = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(present, item), $"the stored item read back as {Py.Repr(present)}");

        var got = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table,
                Key = Item(("device", S("therm-9"))),
                ReturnValues = ReturnValue.ALL_OLD,
            }),
            resp => $"expected a rejection, the call succeeded with {resp}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", "The provided key element does not match the schema"),
            $"DeleteItem without the sort key returned {Py.Repr(got)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, item), $"after the refused delete the item read back as {Py.Repr(kept)}");

        var old = (await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = key, ReturnValues = ReturnValue.ALL_OLD })).Attributes;
        Ensure(Py.Equal(old, item), $"the full-key DeleteItem returned old attributes {Py.Repr(old)}");
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"the deleted item is still readable: {Py.Repr(gone)}");
        var repeat = await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = key, ReturnValues = ReturnValue.ALL_OLD });
        Ensure(
            repeat.Attributes is not { Count: > 0 },
            $"a second delete of the removed key returned old attributes {Py.Repr(repeat.Attributes)}");
    }
}
