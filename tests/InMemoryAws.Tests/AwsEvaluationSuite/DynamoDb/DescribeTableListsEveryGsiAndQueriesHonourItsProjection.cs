// Translated from behavioral/dynamodb/check_describe_table_lists_every_gsi_and_queries_honour_its_projection.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-table-lists-every-gsi-and-queries-honour-its-projection</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeTableListsEveryGsiAndQueriesHonourItsProjection
{
    private const string Check = "describe-table-lists-every-gsi-and-queries-honour-its-projection";

    /// <summary>
    /// DescribeTable returns each global secondary index with its key schema, projection and ARN,
    /// and a Query on each index returns exactly the attributes that projection describes.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-table-lists-every-gsi-and-queries-honour-its-projection")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsidesc-");
        var (byOwner, byCity) = ("owner-keys", "city-include");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("asset", ScalarAttributeType.S),
                new AttributeDefinition("owner", ScalarAttributeType.S),
                new AttributeDefinition("city", ScalarAttributeType.S),
                new AttributeDefinition("since", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("asset", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = byOwner,
                    KeySchema = [new KeySchemaElement("owner", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
                new GlobalSecondaryIndex
                {
                    IndexName = byCity,
                    KeySchema = [new KeySchemaElement("city", KeyType.HASH), new KeySchemaElement("since", KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["label"] },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        var desc = await ddb.AwaitTableAndIndexesActive(
            table, 300, status => $"table or an index was not ACTIVE after 300.0s: {status}", intervalSeconds: 2);

        Ensure(desc.GlobalSecondaryIndexes is not null, $"DescribeTable listed no global indexes: {desc.TableStatus}");
        var gsis = desc.GlobalSecondaryIndexes.ToDictionary(g => g.IndexName);
        Ensure(
            Sorted(gsis.Keys).SequenceEqual(Sorted([byOwner, byCity])),
            $"DescribeTable listed global indexes {Py.Repr(Sorted(gsis.Keys))}, expected both created indexes");
        var (ownerD, cityD) = (gsis[byOwner], gsis[byCity]);
        Ensure(
            Py.Equal(Shown(ownerD.KeySchema), new[] { Key("owner", "HASH") }),
            $"{byOwner} key schema reads {Py.Repr(Shown(ownerD.KeySchema))}");
        Ensure(
            Py.Equal(Shown(cityD.KeySchema), new[] { Key("city", "HASH"), Key("since", "RANGE") }),
            $"{byCity} key schema reads {Py.Repr(Shown(cityD.KeySchema))}");
        Ensure(
            Py.Equal(Shown(ownerD.Projection), new Dictionary<string, object?> { ["ProjectionType"] = "KEYS_ONLY" }),
            $"{byOwner} projection reads {Py.Repr(Shown(ownerD.Projection))}");
        Ensure(
            Py.Equal(Shown(cityD.Projection), new Dictionary<string, object?> { ["ProjectionType"] = "INCLUDE", ["NonKeyAttributes"] = new[] { "label" } }),
            $"{byCity} projection reads {Py.Repr(Shown(cityD.Projection))}");
        var tableArn = desc.TableArn ?? "";
        var arnShape = $"arn:aws[a-z-]*:dynamodb:{Regex.Escape(ctx.Region)}:{Regex.Escape(ctx.Account)}" +
            $":table/{Regex.Escape(table)}";
        Ensure(
            Regex.IsMatch(tableArn, $"^(?:{arnShape})$"),
            $"TableArn is {Py.Repr(tableArn)}, expected " +
            $"arn:<partition>:dynamodb:<region>:<account>:table/{table}");
        foreach (var (name, g) in gsis)
        {
            var wantArn = $"{tableArn}/index/{name}";
            Ensure(g.IndexArn == wantArn, $"{name} IndexArn is {Py.Repr(g.IndexArn)}, expected {Py.Repr(wantArn)}");
        }

        var item = Item(
            ("asset", S("cam-3")), ("owner", S("kim")), ("city", S("oslo")),
            ("since", N("2019")), ("label", S("lobby")), ("serial", S("x-77")));
        await ddb.PutItemAsync(table, item);
        var ownerHits = await IndexHits(ddb, table, byOwner, "#o = :o", Item((":o", S("kim"))), Names(("#o", "owner")));
        Ensure(
            Py.Equal(ownerHits, new[] { Pick(item, "asset", "owner") }),
            $"the KEYS_ONLY index returned {Py.Repr(ownerHits)}; expected the table and index keys only");
        var cityHits = await IndexHits(
            ddb, table, byCity, "#c = :c AND #s >= :s",
            Item((":c", S("oslo")), (":s", N("2000"))),
            Names(("#c", "city"), ("#s", "since")));
        Ensure(
            Py.Equal(cityHits, new[] { Pick(item, "asset", "city", "since", "label") }),
            $"the INCLUDE index returned {Py.Repr(cityHits)}; expected keys plus label only");
    }

    private static Dictionary<string, object?> Key(string name, string type) =>
        new() { ["AttributeName"] = name, ["KeyType"] = type };

    private static Dictionary<string, AttributeValue> Pick(Dictionary<string, AttributeValue> item, params string[] names) =>
        names.ToDictionary(n => n, n => item[n]);

    /// <summary>Query <paramref name="index"/> until it returns at least one item; indexes are eventually consistent.</summary>
    private static async Task<List<Dictionary<string, AttributeValue>>> IndexHits(
        IAmazonDynamoDB ddb,
        string table,
        string index,
        string cond,
        Dictionary<string, AttributeValue> values,
        Dictionary<string, string> names,
        double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var items = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                KeyConditionExpression = cond,
                ExpressionAttributeNames = names,
                ExpressionAttributeValues = values,
            })).Items;
            if (items is { Count: > 0 })
            {
                return items;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"index {Py.Repr(index)} returned nothing after {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
