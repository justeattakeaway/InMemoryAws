// Translated from behavioral/dynamodb/check_multi_attribute_gsi_empty_string_key_component_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.multi-attribute-gsi-empty-string-key-component-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultiAttributeGsiEmptyStringKeyComponentRejected
{
    private const string Check = "multi-attribute-gsi-empty-string-key-component-rejected";
    private const string Index = "by-region-city";

    /// <summary>
    /// An empty string in any one string attribute of a multi-attribute GSI key is refused on PutItem
    /// and UpdateItem and writes nothing, while a non-empty value, or omitting the attribute, is accepted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.multi-attribute-gsi-empty-string-key-component-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddbemptykey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("region", ScalarAttributeType.S),
                new AttributeDefinition("city", ScalarAttributeType.S),
                new AttributeDefinition("rank", ScalarAttributeType.N),
                new AttributeDefinition("street", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("region", KeyType.HASH),
                        new KeySchemaElement("city", KeyType.HASH),
                        new KeySchemaElement("rank", KeyType.RANGE),
                        new KeySchemaElement("street", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Task<Dictionary<string, AttributeValue>?> Stored(string id) => ddb.ConsistentItem(table, Item(("id", S(id))));

        Task<(string? Code, string? Message)> RefusedPut(Dictionary<string, AttributeValue> item) =>
            RefusedWith(() => ddb.PutItemAsync(table, item), Accepted);

        // The first partition-key attribute empty.
        var got = await RefusedPut(Row("bad-region", "lyon", "main", region: ""));
        Ensure(got == ("ValidationException", EmptyKeyMessage("region")), $"PutItem with region '' gave {Py.Repr(got)}");
        Ensure(await Stored("bad-region") is null, "the refused PutItem stored an item");

        // The second partition-key attribute empty.
        got = await RefusedPut(Row("bad-city", "", "main"));
        Ensure(got == ("ValidationException", EmptyKeyMessage("city")), $"PutItem with city '' gave {Py.Repr(got)}");
        Ensure(await Stored("bad-city") is null, "the refused PutItem stored an item");

        // The last sort-key attribute empty.
        got = await RefusedPut(Row("bad-street", "lyon", ""));
        Ensure(got == ("ValidationException", EmptyKeyMessage("street")), $"PutItem with street '' gave {Py.Repr(got)}");
        Ensure(await Stored("bad-street") is null, "the refused PutItem stored an item");

        // Legal neighbours: a non-empty value, and the attribute left out (the item is not indexed);
        // an empty string in a non-key attribute is stored as written.
        var good = Row("good", "lyon", "main");
        await ddb.PutItemAsync(table, good);
        var sparse = Row("sparse", null, "main");
        await ddb.PutItemAsync(table, sparse);
        var stored = await Stored("good");
        Ensure(Py.Equal(stored, good), $"the valid item reads back as {Py.Repr(stored)}");
        stored = await Stored("sparse");
        Ensure(Py.Equal(stored, sparse), $"the item without city reads back as {Py.Repr(stored)}");

        var want = (
            "ValidationException",
            "One or more parameter values are not valid. The update expression attempted to update a " +
            "secondary index key to a value that is not supported. The AttributeValue for a key " +
            "attribute cannot contain an empty string value.");
        foreach (var attr in new[] { "region", "city", "street" })
        {
            got = await RefusedWith(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = Item(("id", S("good"))),
                    UpdateExpression = "SET #k = :v",
                    ExpressionAttributeNames = Names(("#k", attr)),
                    ExpressionAttributeValues = Item((":v", S(""))),
                }),
                Accepted);
            Ensure(got == want, $"UpdateItem SET {attr} = '' gave {Py.Repr(got)}, expected {Py.Repr(want)}");
            stored = await Stored("good");
            Ensure(Py.Equal(stored, good), $"the refused UpdateItem on {attr} changed the item to {Py.Repr(stored)}");
        }

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("id", S("good"))),
            UpdateExpression = "SET city = :c",
            ExpressionAttributeValues = Item((":c", S("nice"))),
        });

        await UntilIndexed(
            ctx,
            async () => SeededTable.Ids((await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = Index,
                KeyConditionExpression = "#r = :r AND city = :c",
                ExpressionAttributeNames = Names(("#r", "region")),
                ExpressionAttributeValues = Item((":r", S("west")), (":c", S("nice"))),
            })).Items),
            ids => ids.SequenceEqual(["good"]),
            "the index partition (west, nice) holding only 'good'");
    }

    private static string Accepted(string answer) => $"the request was expected to be refused but returned {answer}";

    private static Dictionary<string, AttributeValue> Row(string id, string? city, string? street, string region = "west")
    {
        var item = Item(("id", S(id)), ("region", S(region)), ("rank", N("1")), ("note", S("")));
        if (city is not null)
        {
            item["city"] = S(city);
        }

        if (street is not null)
        {
            item["street"] = S(street);
        }

        return item;
    }

    private static string EmptyKeyMessage(string attr) =>
        "One or more parameter values are not valid. A value specified for a secondary index key " +
        "is not supported. The AttributeValue for a key attribute cannot contain an empty string " +
        $"value. IndexName: {Index}, IndexKey: {attr}";
}
