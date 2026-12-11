// Translated from behavioral/dynamodb/check_recreated_table_does_not_inherit_deleted_tables_gsi_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.recreated-table-does-not-inherit-deleted-tables-gsi-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatedTableDoesNotInheritDeletedTablesGsiRejected
{
    private const string Check = "recreated-table-does-not-inherit-deleted-tables-gsi-rejected";
    private const string Index = "by-colour";

    /// <summary>
    /// DeleteTable deletes the table's global secondary indexes with it: a table re-created under
    /// the same name without one describes no GSI, and a Query naming the old index is refused.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DeleteTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.recreated-table-does-not-inherit-deleted-tables-gsi-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-gsidrop-");

        var arnShape = new Regex($"^arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{ctx.Account}:table/{Regex.Escape(name)}$");
        var firstArn = await MakeTable(ddb, name, withIndex: true);
        ctx.OnCleanup(() => Teardown(ddb, name));
        Ensure(arnShape.IsMatch(firstArn), $"CreateTable returned TableArn {Py.Repr(firstArn)}");
        var first = await WaitActive(ddb, name);
        var firstIndexes = (first.GlobalSecondaryIndexes ?? []).Select(i => i.IndexName).ToList();
        Ensure(firstIndexes.SequenceEqual([Index]), $"the first table describes indexes {Py.Repr(first.GlobalSecondaryIndexes)}");

        await ddb.PutItemAsync(name, Item(("pk", S("item-1")), ("colour", S("teal"))));
        var keys = await IndexKeys(ddb, name, "teal");
        Ensure(keys.SequenceEqual(["item-1"]), $"the GSI query on the first table returned {Py.Repr(keys)}");

        await DropTable(ddb, name);

        await MakeTable(ddb, name, withIndex: false);
        ctx.OnCleanup(() => Teardown(ddb, name));
        var second = await WaitActive(ddb, name);
        Ensure(second.GlobalSecondaryIndexes is null, $"the re-created table describes indexes {Py.Repr(second.GlobalSecondaryIndexes)}");
        Ensure(arnShape.IsMatch(second.TableArn), $"the re-created table's ARN does not name it: {Py.Repr(second.TableArn)}");

        var (_, error) = await FidelityContext.Capture(() => QueryColour(ddb, name, "teal"));
        if (error is null)
        {
            throw Fail("expected the call to be refused, but it succeeded");
        }

        var got = (error.Code, error.Message ?? string.Empty);
        Ensure(
            got == ("ValidationException", $"The table does not have the specified index: {Index}"),
            $"a Query naming the deleted table's index answered {Py.Repr(got)}");

        var left = await ddb.ScanAsync(new ScanRequest { TableName = name, ConsistentRead = true });
        Ensure((left.Items ?? []).Count == 0 && left.Count == 0, $"the re-created table still holds items: {Py.Repr(left.Items)}");

        await ddb.PutItemAsync(name, Item(("pk", S("item-2")), ("colour", S("teal"))));
        var back = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("pk", S("item-2"))), ConsistentRead = true });
        Ensure(
            Py.Equal(back.Item, Item(("pk", S("item-2")), ("colour", S("teal")))),
            $"the base-table read on the re-created table returned {Py.Repr(back.Item)}");
    }

    private static Task<QueryResponse> QueryColour(IAmazonDynamoDB ddb, string name, string colour) => ddb.QueryAsync(new QueryRequest
    {
        TableName = name,
        IndexName = Index,
        KeyConditionExpression = "colour = :c",
        ExpressionAttributeValues = Item((":c", S(colour))),
    });

    private static async Task Teardown(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await DropTable(ddb, name);
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    private static async Task<string> MakeTable(IAmazonDynamoDB ddb, string name, bool withIndex)
    {
        var request = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        };
        if (withIndex)
        {
            request.AttributeDefinitions.Add(new AttributeDefinition("colour", ScalarAttributeType.S));
            request.GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("colour", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ];
        }

        return (await ddb.CreateTableAsync(request)).TableDescription.TableArn;
    }

    /// <summary>DescribeTable once the table and every index on it are ACTIVE.</summary>
    private static async Task<TableDescription> WaitActive(IAmazonDynamoDB ddb, string name, double budgetSeconds = 300.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var indexes = table.GlobalSecondaryIndexes ?? [];
            if (table.TableStatus == TableStatus.ACTIVE && indexes.All(i => i.IndexStatus == IndexStatus.ACTIVE))
            {
                return table;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"table not ACTIVE after {budgetSeconds}s: {Py.Repr(table.TableStatus?.Value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The pk values a GSI query for <paramref name="colour"/> returns once the indexed item has propagated.</summary>
    private static async Task<List<string>> IndexKeys(IAmazonDynamoDB ddb, string name, string colour, double budgetSeconds = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var items = (await QueryColour(ddb, name, colour)).Items ?? [];
            if (items.Count > 0)
            {
                return [.. items.Select(i => i["pk"].S).OrderBy(k => k, StringComparer.Ordinal)];
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"the GSI never returned the item written {budgetSeconds}s earlier");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
