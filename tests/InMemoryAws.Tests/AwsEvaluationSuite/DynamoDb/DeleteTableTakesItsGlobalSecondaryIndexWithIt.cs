// Translated from behavioral/dynamodb/check_delete_table_takes_its_global_secondary_index_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-table-takes-its-global-secondary-index-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteTableTakesItsGlobalSecondaryIndexWithIt
{
    private const string Check = "delete-table-takes-its-global-secondary-index-with-it";
    private const string Index = "by-colour";

    /// <summary>
    /// Deleting a table deletes its global secondary index and the index's entries: a table
    /// re-created under the same name without the index has no such index to query, and holds no items.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/GSI.OnlineOps.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-table-takes-its-global-secondary-index-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-dtgsi-");
        List<KeySchemaElement> Key() => [new KeySchemaElement("sku", KeyType.HASH)];

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("sku", ScalarAttributeType.S),
                new AttributeDefinition("colour", ScalarAttributeType.S),
            ],
            KeySchema = Key(),
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("colour", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => RemoveTable(ddb, name));
        var first = await UntilActive(ddb, name);
        var firstIndexes = (first.GlobalSecondaryIndexes ?? []).Select(g => g.IndexName).ToList();
        Ensure(firstIndexes.SequenceEqual([Index]), $"the new table lists indexes {Py.Repr(firstIndexes)}");

        await ddb.PutItemAsync(name, Item(("sku", S("lamp-01")), ("colour", S("teal"))));
        var clock = FidelityTime.StartNew();
        List<Dictionary<string, AttributeValue>> hits;
        while (true)
        {
            hits = (await QueryTeal(ddb, name)).Items ?? [];
            if (hits.Count > 0)
            {
                break;
            }

            Ensure(clock.Elapsed.TotalSeconds < 60, "the written item never appeared in the index");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var skus = hits.Select(h => h["sku"].S).ToList();
        Ensure(skus.SequenceEqual(["lamp-01"]), $"index query returned {Py.Repr(hits)}");

        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
        var gone = await Refusal(() => QueryTeal(ddb, name));
        Ensure(gone == ("ResourceNotFoundException", "Requested resource not found"), $"querying the index of the deleted table answered {Py.Repr(gone)}");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("sku", ScalarAttributeType.S)],
            KeySchema = Key(),
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        var second = await UntilActive(ddb, name);
        Ensure(second.GlobalSecondaryIndexes is null, $"the re-created table still lists indexes {Py.Repr(second.GlobalSecondaryIndexes)}");

        // A just re-created table may answer not-found on the data plane briefly; read until it serves.
        clock = FidelityTime.StartNew();
        ScanResponse left;
        while (true)
        {
            try
            {
                left = await ddb.ScanAsync(new ScanRequest { TableName = name, ConsistentRead = true });
                break;
            }
            catch (ResourceNotFoundException)
            {
                Ensure(clock.Elapsed.TotalSeconds < 60, "the re-created table never served a Scan");
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }

        Ensure((left.Items ?? []).Count == 0 && left.Count == 0, $"the re-created table still holds items {Py.Repr(left.Items)}");

        var stale = await Refusal(() => QueryTeal(ddb, name));
        Ensure(
            stale == ("ValidationException", $"The table does not have the specified index: {Index}"),
            $"querying the old index name on the re-created table answered {Py.Repr(stale)}");

        var read = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("sku", S("lamp-01"))), ConsistentRead = true });
        Ensure(read.Item is null, "the item written before the delete is readable from the re-created table");
    }

    private static Task<QueryResponse> QueryTeal(IAmazonDynamoDB ddb, string name) => ddb.QueryAsync(new QueryRequest
    {
        TableName = name,
        IndexName = Index,
        KeyConditionExpression = "colour = :c",
        ExpressionAttributeValues = Item((":c", S("teal"))),
    });

    /// <summary><c>_refusal(call)</c>: (code, message) of the error the call raises; a success is itself a failure.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"the request was expected to be refused, yet it returned {Py.Repr(answer)}");
        }

        return (error.Code, error.Message ?? string.Empty);
    }

    private static async Task RemoveTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>DescribeTable once the table and every index on it report ACTIVE.</summary>
    private static async Task<TableDescription> UntilActive(IAmazonDynamoDB ddb, string name)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var indexes = table.GlobalSecondaryIndexes ?? [];
            if (table.TableStatus == TableStatus.ACTIVE && indexes.All(g => g.IndexStatus == IndexStatus.ACTIVE))
            {
                return table;
            }

            if (clock.Elapsed.TotalSeconds > 300)
            {
                throw Fail($"table {name} not ACTIVE in 300s: {Py.Repr(table.TableStatus?.Value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
