// Translated from behavioral/dynamodb/check_transact_write_items_collection_metrics_name_each_written_lsi_collection.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-collection-metrics-name-each-written-lsi-collection</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsCollectionMetricsNameEachWrittenLsiCollection
{
    private const string Check = "transact-write-items-collection-metrics-name-each-written-lsi-collection";

    /// <summary>
    /// TransactWriteItems with ReturnItemCollectionMetrics=SIZE reports, for the LSI table only, the
    /// collections its Puts, Updates and Deletes wrote, each once; a ConditionCheck and a plain table add none.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-collection-metrics-name-each-written-lsi-collection")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var ledger = FidelityContext.UniqueName("sim2real-behav-txicl-");
        var side = FidelityContext.UniqueName("sim2real-behav-txicp-");
        List<Tag> tag = [new Tag { Key = "sim2real", Value = Check }];
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = ledger,
            KeySchema = [new KeySchemaElement("acct", KeyType.HASH), new KeySchemaElement("txn", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("acct", ScalarAttributeType.S),
                new AttributeDefinition("txn", ScalarAttributeType.S),
                new AttributeDefinition("posted", ScalarAttributeType.S),
            ],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-posted",
                    KeySchema = [new KeySchemaElement("acct", KeyType.HASH), new KeySchemaElement("posted", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = tag,
        });
        ctx.OnCleanup(DropTable(ddb, ledger, waitMaxAttempts: 150));
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = side,
            KeySchema = [new KeySchemaElement("acct", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("acct", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = tag,
        });
        ctx.OnCleanup(DropTable(ddb, side, waitMaxAttempts: 150));
        foreach (var name in new[] { ledger, side })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        }

        static Dictionary<string, AttributeValue> Key(string acct, string txn) => Item(("acct", S(acct)), ("txn", S(txn)));
        static Dictionary<string, AttributeValue> Posted(string acct, string txn, string posted) =>
            Item(("acct", S(acct)), ("txn", S(txn)), ("posted", S(posted)));

        foreach (var acct in new[] { "north", "south", "west" })
        {
            await ddb.PutItemAsync(ledger, Posted(acct, "t0", "2020-01-01"));
        }

        var output = await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = ledger, Item = Posted("east", "t1", "2021-03-04") } },
                new TransactWriteItem { Put = new Put { TableName = ledger, Item = Posted("east", "t2", "2021-03-05") } },
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = ledger,
                        Key = Key("north", "t0"),
                        UpdateExpression = "SET posted = :p",
                        ExpressionAttributeValues = Item((":p", S("2022-05-06"))),
                    },
                },
                new TransactWriteItem { Delete = new Delete { TableName = ledger, Key = Key("south", "t0") } },
                new TransactWriteItem
                {
                    ConditionCheck = new ConditionCheck { TableName = ledger, Key = Key("west", "t0"), ConditionExpression = "attribute_exists(posted)" },
                },
                new TransactWriteItem { Put = new Put { TableName = side, Item = Item(("acct", S("east"))) } },
            ],
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        var metrics = output.ItemCollectionMetrics ?? [];
        Ensure(
            metrics.Count == 1 && metrics.ContainsKey(ledger),
            $"only the LSI table is listed; {metrics.Count} table entries, ledger listed={Py.Repr(metrics.ContainsKey(ledger))}, " +
            $"plain listed={Py.Repr(metrics.ContainsKey(side))}");
        var reported = KeysReported(metrics, ledger);
        Ensure(
            reported.SequenceEqual(["east", "north", "south"]),
            "each collection a Put, Update or Delete wrote is reported once and the ConditionCheck's is not; " +
            $"got {Py.Repr(reported)}");

        var north = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = ledger,
            IndexName = "by-posted",
            KeyConditionExpression = "acct = :a AND posted > :d",
            ExpressionAttributeValues = Item((":a", S("north")), (":d", S("2022-01-01"))),
            ConsistentRead = true,
        })).Items;
        Ensure(north.Select(i => i["txn"].S).SequenceEqual(["t0"]), $"the update moved north into the LSI range, got {Py.Repr(north)}");
        var south = await ddb.ConsistentItem(ledger, Key("south", "t0"));
        Ensure(south is null, $"the transactional delete left the item behind: {Py.Repr(south)}");
        var east = await ddb.ConsistentItem(ledger, Key("east", "t1"));
        Ensure(Py.Equal(east, Posted("east", "t1", "2021-03-04")), $"the transactional put reads back as {Py.Repr(east)}");

        var quiet = await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = [new TransactWriteItem { Put = new Put { TableName = side, Item = Item(("acct", S("solo"))) } }],
            ReturnItemCollectionMetrics = ReturnItemCollectionMetrics.SIZE,
        });
        Ensure(
            (quiet.ItemCollectionMetrics?.Count ?? 0) == 0,
            $"a transaction on a table without an LSI reports no collections, got {Py.Repr(quiet.ItemCollectionMetrics)}");
    }

    /// <summary>The checks' <c>_keys_reported</c>: sorted partition key values of one table's metrics entries, each with ordered bounds.</summary>
    private static List<string> KeysReported(Dictionary<string, List<ItemCollectionMetrics>> metrics, string table)
    {
        var found = new List<string>();
        foreach (var entry in metrics[table])
        {
            var key = entry.ItemCollectionKey;
            Ensure(key.Keys.SequenceEqual(["acct"]), $"ItemCollectionKey holds only the partition key, got {Py.Repr(Sorted(key.Keys))}");
            var bounds = entry.SizeEstimateRangeGB;
            Ensure(bounds.Count == 2 && 0 <= bounds[0] && bounds[0] <= bounds[1], $"size estimate is not two ordered bounds: {Py.Repr(bounds)}");
            found.Add(key["acct"].S);
        }

        return Sorted(found);
    }
}
