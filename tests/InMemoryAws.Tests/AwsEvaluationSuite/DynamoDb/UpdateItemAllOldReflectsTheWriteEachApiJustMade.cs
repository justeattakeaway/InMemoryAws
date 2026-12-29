// Translated from behavioral/dynamodb/check_update_item_all_old_reflects_the_write_each_api_just_made.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-all-old-reflects-the-write-each-api-just-made</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAllOldReflectsTheWriteEachApiJustMade
{
    private const string Check = "update-item-all-old-reflects-the-write-each-api-just-made";

    /// <summary>
    /// The item UpdateItem returns with ReturnValues ALL_OLD is strongly consistent: right after a
    /// PutItem, BatchWriteItem, TransactWriteItems or PartiQL UPDATE it is exactly what that write left,
    /// and the ALL_NEW of each bump is exactly the item a consistent GetItem then reads.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateItem.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-all-old-reflects-the-write-each-api-just-made")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-ddb-rvcons-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 120));
        await ddb.UntilActive(name, Math.Max(10.0, ctx.TimeLeftSeconds - 90.0), _ => $"table {name} never became ACTIVE");

        var key = Item(("pk", S("doc")));

        // ADD 1 to seq; ALL_OLD must equal what `writer` just stored.
        async Task<Dictionary<string, AttributeValue>> Bump(string writer, Dictionary<string, AttributeValue> leftBehind)
        {
            var old = (await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = "ADD seq :one",
                ExpressionAttributeValues = Item((":one", N("1"))),
                ReturnValues = ReturnValue.ALL_OLD,
            })).Attributes;
            Ensure(
                Py.Equal(old, leftBehind),
                $"ALL_OLD right after the {writer} write was {Py.Repr(old)}, expected {Py.Repr(leftBehind)}");
            var @new = (await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = name,
                Key = key,
                UpdateExpression = "SET touched = :w",
                ExpressionAttributeValues = Item((":w", S(writer))),
                ReturnValues = ReturnValue.ALL_NEW,
            })).Attributes;
            var read = await ddb.ConsistentItem(name, key);
            Ensure(Py.Equal(@new, read), $"ALL_NEW after the {writer} write was {Py.Repr(@new)}, a consistent read {Py.Repr(read)}");
            var seq = int.Parse(@new["seq"].N, CultureInfo.InvariantCulture);
            Ensure(
                Py.Equal(@new, Spread(leftBehind, ("seq", N(seq.ToString(CultureInfo.InvariantCulture))), ("touched", S(writer)))),
                $"ALL_NEW after the {writer} write was {Py.Repr(@new)}");
            return @new;
        }

        var putItem = Spread(key, ("seq", N("10")), ("source", S("put")));
        await ddb.PutItemAsync(name, putItem);
        var afterPut = await Bump("PutItem", putItem);
        Ensure(Py.Equal(afterPut["seq"], N("11")), $"seq after one ADD on 10 was {Py.Repr(afterPut["seq"])}");

        var batchItem = Spread(key, ("seq", N("20")), ("source", S("batch")));
        var unprocessed = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new() { [name] = [new WriteRequest { PutRequest = new PutRequest { Item = batchItem } }] },
        })).UnprocessedItems;
        Ensure(unprocessed is null or { Count: 0 }, $"a one-item BatchWriteItem left items unprocessed: {Py.Repr(unprocessed)}");
        var afterBatch = await Bump("BatchWriteItem", batchItem);
        Ensure(Py.Equal(afterBatch["seq"], N("21")), $"seq after one ADD on 20 was {Py.Repr(afterBatch["seq"])}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = name,
                        Key = key,
                        UpdateExpression = "SET seq = :s, #src = :src REMOVE touched",
                        ExpressionAttributeNames = Names(("#src", "source")),
                        ExpressionAttributeValues = Item((":s", N("30")), (":src", S("transact"))),
                    },
                },
            ],
        });
        var transactItem = Spread(key, ("seq", N("30")), ("source", S("transact")));
        var afterTransact = await Bump("TransactWriteItems", transactItem);
        Ensure(Py.Equal(afterTransact["seq"], N("31")), $"seq after one ADD on 30 was {Py.Repr(afterTransact["seq"])}");

        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{name}\" SET seq = ? SET \"source\" = ? REMOVE touched WHERE pk = ?",
            Parameters = [N("40"), S("partiql"), S("doc")],
        });
        var partiqlItem = Spread(key, ("seq", N("40")), ("source", S("partiql")));
        var afterPartiql = await Bump("ExecuteStatement", partiqlItem);
        Ensure(Py.Equal(afterPartiql["seq"], N("41")), $"seq after one ADD on 40 was {Py.Repr(afterPartiql["seq"])}");
    }
}
