// Translated from behavioral/dynamodb/check_get_item_by_a_global_index_key_instead_of_the_table_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-by-a-global-index-key-instead-of-the-table-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemByAGlobalIndexKeyInsteadOfTheTableKeyRejected
{
    private const string Check = "get-item-by-a-global-index-key-instead-of-the-table-key-rejected";
    private const string Gsi = "by-handle";

    /// <summary>
    /// GetItem takes the table's own primary key: a Key holding a global secondary index's key is
    /// refused, though a Query of that index finds the item and its table key then reads it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.get-item-by-a-global-index-key-instead-of-the-table-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-gikey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("account_no", ScalarAttributeType.S),
                new AttributeDefinition("handle", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("account_no", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Gsi,
                    KeySchema = [new KeySchemaElement("handle", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(300);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(name)).Table;
            if (desc.TableStatus == TableStatus.ACTIVE && (desc.GlobalSecondaryIndexes ?? []).All(g => g.IndexStatus == IndexStatus.ACTIVE))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table not ACTIVE in 300s: {Py.Repr(desc.TableStatus?.Value)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var item = Item(("account_no", S("acct-0042")), ("handle", S("otter")), ("tier", S("gold")));
        await ddb.PutItemAsync(name, item);
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        List<Dictionary<string, AttributeValue>> hits;
        while (true)
        {
            hits = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = Gsi,
                KeyConditionExpression = "handle = :h",
                ExpressionAttributeValues = Item((":h", S("otter"))),
            })).Items ?? [];
            if (hits.Count > 0)
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, "the item never appeared in the index");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(
            Py.Equal(hits, new[] { Item(("account_no", S("acct-0042")), ("handle", S("otter"))) }),
            $"the index Query returned {Py.Repr(hits)}");
        var got = (await Refusal(
            () => ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("handle", S("otter"))), ConsistentRead = true }),
            answer => $"the request was expected to be refused, yet it returned {answer}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", "The provided key element does not match the schema"),
            $"GetItem keyed by the index attribute answered {Py.Repr(got)}");
        var found = await ddb.ConsistentItem(name, Item(("account_no", hits[0]["account_no"])));
        Ensure(
            Py.Equal(found, item),
            $"GetItem with the table key from the index returned {Py.Repr(found)}, expected {Py.Repr(item)}");
        var stored = (await ddb.ScanAsync(new ScanRequest { TableName = name, ConsistentRead = true })).Items;
        Ensure(Py.Equal(stored, new[] { item }), $"after the refused read the table holds {Py.Repr(stored)}");
    }
}
