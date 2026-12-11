// Translated from behavioral/dynamodb/check_describe_table_reports_each_gsi_and_its_query_returns_that_projection.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-table-reports-each-gsi-and-its-query-returns-that-projection</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeTableReportsEachGsiAndItsQueryReturnsThatProjection
{
    private const string Check = "describe-table-reports-each-gsi-and-its-query-returns-that-projection";

    private static readonly (string Name, List<KeySchemaElement> KeySchema, Projection Projection)[] Specs =
    [
        (
            "by-shelf",
            [new KeySchemaElement("shelf", KeyType.HASH)],
            new Projection { ProjectionType = ProjectionType.KEYS_ONLY }),
        (
            "by-shelf-cost",
            [new KeySchemaElement("shelf", KeyType.HASH), new KeySchemaElement("cost", KeyType.RANGE)],
            new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["label"] }),
    ];

    private static readonly Dictionary<string, AttributeValue>[] Stock =
    [
        Item(("sku", S("s-1")), ("shelf", S("north")), ("cost", N("30")), ("label", S("lamp")), ("memo", S("fragile"))),
        Item(("sku", S("s-2")), ("shelf", S("north")), ("cost", N("10")), ("label", S("mug")), ("memo", S("boxed"))),
        Item(("sku", S("s-3")), ("shelf", S("south")), ("cost", N("5")), ("memo", S("loose"))),
    ];

    /// <summary>
    /// DescribeTable reports every global secondary index with its key schema, projection and ARN,
    /// and a Query on each index returns exactly the attributes that description says it projects.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-table-reports-each-gsi-and-its-query-returns-that-projection")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-gsidesc-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("sku", ScalarAttributeType.S),
                new AttributeDefinition("shelf", ScalarAttributeType.S),
                new AttributeDefinition("cost", ScalarAttributeType.N),
            ],
            KeySchema = [new KeySchemaElement("sku", KeyType.HASH)],
            GlobalSecondaryIndexes = [.. Specs.Select(s => new GlobalSecondaryIndex { IndexName = s.Name, KeySchema = s.KeySchema, Projection = s.Projection })],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableWhenSettled(ddb, name));
        var table = await ddb.AwaitTableAndIndexesActive(name, 300, _ => $"table {Py.Repr(name)} and its indexes were not ACTIVE within 300.0s");

        var described = table.GlobalSecondaryIndexes.ToDictionary(ix => ix.IndexName);
        Ensure(
            described.Keys.ToHashSet().SetEquals(Specs.Select(s => s.Name)),
            $"DescribeTable listed indexes {Py.Repr(Sorted(described.Keys))}");
        foreach (var (index, keySchema, projection) in Specs)
        {
            var got = described[index];
            Ensure(Py.Equal(Shown(got.KeySchema), Shown(keySchema)), $"{Py.Repr(index)} KeySchema was {Py.Repr(Shown(got.KeySchema))}");
            Ensure(Py.Equal(Shown(got.Projection), Shown(projection)), $"{Py.Repr(index)} Projection was {Py.Repr(Shown(got.Projection))}");
            Ensure(
                got.IndexArn == $"{table.TableArn}/index/{index}",
                $"{Py.Repr(index)} IndexArn {Py.Repr(got.IndexArn)} is not under the table's ARN");
            Ensure(got.Backfilling is null, $"{Py.Repr(index)} made with the table reported Backfilling {got.Backfilling}");
        }

        Ensure(
            table.LocalSecondaryIndexes is null,
            $"a table with no local index described {Py.Repr(table.LocalSecondaryIndexes?.Select(l => l.IndexName))}");

        foreach (var row in Stock)
        {
            await ddb.PutItemAsync(name, row);
        }

        var keysOnly = await QueryUntil(ddb, name, "by-shelf", "north", 2);
        var shapes = keysOnly.Select(i => Sorted(i.Keys)).OrderBy(s => string.Join("\0", s), StringComparer.Ordinal).ToList();
        Ensure(
            Py.Equal(shapes, new[] { new[] { "shelf", "sku" }, new[] { "shelf", "sku" } }),
            $"the KEYS_ONLY index returned attribute sets {Py.Repr(shapes)}");
        var included = await QueryUntil(ddb, name, "by-shelf-cost", "north", 2);
        Ensure(
            included.Select(i => i["cost"].N).SequenceEqual(["10", "30"]),
            $"the INCLUDE index did not return its sort key in ascending order: {Py.Repr(included)}");
        var want = new[] { Stock[1], Stock[0] }.Select(row => Pick(row, "sku", "shelf", "cost", "label")).ToList();
        Ensure(Py.Equal(included, want), $"the INCLUDE index returned {Py.Repr(included)}, expected {Py.Repr(want)}");
        var unlabelled = await QueryUntil(ddb, name, "by-shelf-cost", "south", 1);
        Ensure(
            Py.Equal(unlabelled, new[] { Pick(Stock[2], "sku", "shelf", "cost") }),
            $"an item without the included attribute came back as {Py.Repr(unlabelled)}");
    }

    private static Dictionary<string, AttributeValue> Pick(Dictionary<string, AttributeValue> item, params string[] names) =>
        names.ToDictionary(n => n, n => item[n]);

    /// <summary>Query <paramref name="index"/> for <paramref name="shelf"/> until it holds <paramref name="count"/> items; index reads lag the table.</summary>
    private static async Task<List<Dictionary<string, AttributeValue>>> QueryUntil(
        IAmazonDynamoDB ddb, string name, string index, string shelf, int count, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var items = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = index,
                KeyConditionExpression = "shelf = :s",
                ExpressionAttributeValues = Item((":s", S(shelf))),
            })).Items ?? [];
            if (items.Count == count)
            {
                return items;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{Py.Repr(index)} held {items.Count} item(s) for {Py.Repr(shelf)}, never {count}, in {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
