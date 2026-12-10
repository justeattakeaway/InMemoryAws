// Translated from behavioral/dynamodb/check_get_item_keyed_by_a_gsi_attribute_rejected_while_the_index_finds_the_item.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-keyed-by-a-gsi-attribute-rejected-while-the-index-finds-the-item</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemKeyedByAGsiAttributeRejectedWhileTheIndexFindsTheItem
{
    private const string Check = "get-item-keyed-by-a-gsi-attribute-rejected-while-the-index-finds-the-item";
    private const string Index = "by-handle";

    private static readonly Dictionary<string, AttributeValue> Member =
        Item(("member", S("m-100")), ("handle", S("quiet-heron")), ("tier", S("gold")));

    /// <summary>
    /// GetItem takes only the table's own primary key: a key made of a global secondary index's
    /// key attribute is refused, while the table key reads the item and Query on the index finds it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.get-item-keyed-by-a-gsi-attribute-rejected-while-the-index-finds-the-item")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-getgsikey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("member", ScalarAttributeType.S),
                new AttributeDefinition("handle", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("member", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("handle", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableWhenSettled(ddb, name));
        await ddb.AwaitTableAndIndexesActive(name, 300, _ => $"table {Py.Repr(name)} and its index were not ACTIVE within 300.0s");

        await ddb.PutItemAsync(name, Member);
        var byTableKey = await ddb.ConsistentItem(name, Item(("member", Member["member"])));
        Ensure(
            Py.Equal(byTableKey, Member),
            $"GetItem by the table key returned {Py.Repr(byTableKey)}, expected {Py.Repr(Member)}");
        var refused = (await Refusal(
            () => ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("handle", Member["handle"])), ConsistentRead = true }),
            answer => $"the call was expected to be refused but answered {answer}")).CodeAndMessage();
        Ensure(
            refused == ("ValidationException", "The provided key element does not match the schema"),
            $"GetItem keyed by the index attribute answered {Py.Repr(refused)}");
        var hits = await IndexHits(ddb, name, Member["handle"].S);
        Ensure(
            Py.Equal(hits, new[] { Item(("member", Member["member"]), ("handle", Member["handle"])) }),
            $"the keys-only index returned {Py.Repr(hits)}, expected only the table and index key attributes");
    }

    /// <summary>Query the index for <paramref name="handle"/> until it answers an item; index reads are eventually consistent.</summary>
    private static async Task<List<Dictionary<string, AttributeValue>>> IndexHits(IAmazonDynamoDB ddb, string name, string handle, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var items = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = Index,
                KeyConditionExpression = "handle = :h",
                ExpressionAttributeValues = Item((":h", S(handle))),
            })).Items;
            if (items is { Count: > 0 })
            {
                return items;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"the index never returned an item for handle {Py.Repr(handle)} in {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
