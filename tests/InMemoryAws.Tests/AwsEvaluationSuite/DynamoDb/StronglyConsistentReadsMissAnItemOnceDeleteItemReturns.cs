// Translated from behavioral/dynamodb/check_strongly_consistent_reads_miss_an_item_once_delete_item_returns.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.strongly-consistent-reads-miss-an-item-once-delete-item-returns</summary>
[Category("AwsEvaluationSuite")]
public sealed class StronglyConsistentReadsMissAnItemOnceDeleteItemReturns
{
    private const string Check = "strongly-consistent-reads-miss-an-item-once-delete-item-returns";

    /// <summary>
    /// Once DeleteItem returns, every strongly consistent read path (GetItem, Query, BatchGetItem,
    /// TransactGetItems) misses the item while its sibling stays readable, and a delete guarded by
    /// attribute_exists on the gone item fails its condition.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.strongly-consistent-reads-miss-an-item-once-delete-item-returns")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-delread-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("owner", ScalarAttributeType.S),
                new AttributeDefinition("slot", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("owner", KeyType.HASH), new KeySchemaElement("slot", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Drop(ddb, table));
        var settled = await AwaitStatus(ddb, table);
        Ensure(settled == "ACTIVE", $"the new table settled at {Py.Repr(settled)}");

        var goneKey = Item(("owner", S("acct-7")), ("slot", S("alpha")));
        var keptKey = Item(("owner", S("acct-7")), ("slot", S("beta")));
        var goneItem = Item(("owner", S("acct-7")), ("slot", S("alpha")), ("colour", S("teal")), ("weight", N("12")));
        var keptItem = Item(("owner", S("acct-7")), ("slot", S("beta")), ("colour", S("amber")), ("weight", N("30")));
        await ddb.PutItemAsync(table, goneItem);
        await ddb.PutItemAsync(table, keptItem);
        var before = await ddb.ConsistentItem(table, goneKey);
        Ensure(Py.Equal(before, goneItem), $"the written item read back as {Py.Repr(before)}");

        var removed = await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = goneKey, ReturnValues = ReturnValue.ALL_OLD });
        Ensure(
            Py.Equal(removed.Attributes, goneItem),
            $"DeleteItem ALL_OLD returned {Py.Repr(removed.Attributes)}, expected the stored item");
        var after = await ddb.ConsistentItem(table, goneKey);
        Ensure(after is null, $"a consistent GetItem after DeleteItem still returned {Py.Repr(after)}");
        var queried = await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            KeyConditionExpression = "#o = :o",
            ExpressionAttributeNames = Names(("#o", "owner")),
            ExpressionAttributeValues = Item((":o", S("acct-7"))),
            ConsistentRead = true,
        });
        Ensure(
            Py.Equal(queried.Items, new[] { keptItem }),
            $"a consistent Query of the partition returned {Py.Repr(queried.Items)}, expected only the sibling");

        var pending = new Dictionary<string, KeysAndAttributes>
        {
            [table] = new KeysAndAttributes { Keys = [goneKey, keptKey], ConsistentRead = true },
        };
        var batchItems = new List<Dictionary<string, AttributeValue>>();
        for (var i = 0; i < 5; i++)
        {
            var answer = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = pending });
            batchItems.AddRange(answer.Responses?.GetValueOrDefault(table) ?? []);
            pending = answer.UnprocessedKeys ?? [];
            if (pending.Count == 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(pending.Count == 0, $"BatchGetItem left keys unprocessed after 5 rounds: {Py.Repr(pending.Keys)}");
        Ensure(
            Py.Equal(batchItems, new[] { keptItem }),
            $"a consistent BatchGetItem of both keys returned {Py.Repr(batchItems)}, expected only the sibling");

        var txn = (await ddb.TransactGetItemsAsync(new TransactGetItemsRequest
        {
            TransactItems =
            [
                new TransactGetItem { Get = new Get { TableName = table, Key = goneKey } },
                new TransactGetItem { Get = new Get { TableName = table, Key = keptKey } },
            ],
        })).Responses;
        Ensure(txn[0].Item is null, $"TransactGetItems still returned the deleted item: {Py.Repr(txn[0].Item)}");
        Ensure(Py.Equal(txn[1].Item, keptItem), $"TransactGetItems read the sibling as {Py.Repr(txn[1].Item)}");

        var guarded = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table,
                Key = goneKey,
                ConditionExpression = "attribute_exists(#o)",
                ExpressionAttributeNames = Names(("#o", "owner")),
            }),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            guarded == ConditionFailed,
            $"a delete guarded by attribute_exists on the deleted item answered {Py.Repr(guarded)}");
        var sibling = await ddb.ConsistentItem(table, keptKey);
        Ensure(Py.Equal(sibling, keptItem), $"the sibling item read back as {Py.Repr(sibling)}");
    }

    /// <summary>Poll DescribeTable until the table leaves CREATING/UPDATING; returns the status it settles at.</summary>
    private static async Task<string?> AwaitStatus(IAmazonDynamoDB ddb, string table, double budgetSeconds = 120.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            if (status is not ("CREATING" or "UPDATING"))
            {
                return status;
            }

            if (FidelityTime.UtcNow >= deadline)
            {
                throw Fail($"table still {Py.Repr(status)} after {budgetSeconds:0.0} s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Delete the table once it accepts a delete, then wait until DescribeTable no longer finds it.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string table)
    {
        try
        {
            await AwaitStatus(ddb, table);
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 60);
    }
}
