// Translated from behavioral/dynamodb/check_create_table_gsi_key_type_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-gsi-key-type-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableGsiKeyTypeOutsideEnumRejected
{
    private const string Check = "create-table-gsi-key-type-outside-enum-rejected";
    private const double IndexQueryTimeoutSeconds = 120;

    private static CreateTableRequest TableSpec(string name, string sortKeyType) => new()
    {
        TableName = name,
        BillingMode = BillingMode.PAY_PER_REQUEST,
        AttributeDefinitions =
        [
            new("orderId", ScalarAttributeType.S),
            new("store", ScalarAttributeType.S),
            new("placedAt", ScalarAttributeType.S),
        ],
        KeySchema = [new("orderId", KeyType.HASH)],
        GlobalSecondaryIndexes =
        [
            new GlobalSecondaryIndex
            {
                IndexName = "store-by-time",
                KeySchema = [new("store", KeyType.HASH), new("placedAt", sortKeyType)],
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>
    /// A GSI key element whose KeyType is outside HASH/RANGE refuses the whole CreateTable, while
    /// the RANGE twin builds an index that serves its sort key in ascending order.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-gsi-key-type-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var refused = FidelityContext.UniqueName("sim2real-ddb-gsikt-bad-");
        var twin = FidelityContext.UniqueName("sim2real-ddb-gsikt-ok-");
        // Registered first so a target that wrongly accepts the refused spec still removes the table.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 150));
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(TableSpec(refused, "SORT")),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'SORT' at "
            + "'globalSecondaryIndexes.1.member.keySchema.2.member.keyType' failed to satisfy "
            + "constraint: Member must satisfy enum value set: [HASH, RANGE]"),
            $"a GSI KeyType of 'SORT' answered {Py.Repr(got)}");
        var missing = await ddb.DescribeTableRefusal(refused);
        Ensure(missing == DynamoDbTableChecks.TableNotFound(refused), $"after the refused CreateTable, DescribeTable answered {Py.Repr(missing)}");

        await ddb.CreateTableAsync(TableSpec(twin, "RANGE"));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, twin, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(twin, delaySeconds: 2, maxAttempts: 120);
        var indexes = (await ddb.DescribeTableAsync(twin)).Table.GlobalSecondaryIndexes;
        var schemas = indexes.ToDictionary(i => i.IndexName, i => (object?)DynamoDbTableChecks.KeySchemaDicts(i.KeySchema), StringComparer.Ordinal);
        var wantSchemas = new Dictionary<string, object?>
        {
            ["store-by-time"] = DynamoDbTableChecks.KeySchemaDicts([new("store", KeyType.HASH), new("placedAt", KeyType.RANGE)]),
        };
        Ensure(Py.Equal(schemas, wantSchemas), $"the RANGE twin's GSI key schema came back as {Py.Repr(schemas)}");

        (string Order, string Store, string Placed)[] writes =
        [
            ("o-3", "north", "2026-03-01"), ("o-1", "north", "2026-01-15"),
            ("o-2", "north", "2026-02-07"), ("o-4", "south", "2026-01-01"),
        ];
        foreach (var (order, store, placed) in writes)
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = twin,
                Item = Item(("orderId", S(order)), ("store", S(store)), ("placedAt", S(placed))),
            });
        }

        // A GSI is updated asynchronously: poll until every north order is visible through it.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexQueryTimeoutSeconds);
        List<(string, string)> seen;
        while (true)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = twin,
                IndexName = "store-by-time",
                KeyConditionExpression = "#store = :s AND placedAt >= :from",
                ExpressionAttributeNames = Names(("#store", "store")),
                ExpressionAttributeValues = Item((":s", S("north")), (":from", S("2026-01-01"))),
            });
            seen = [.. page.Items.Select(i => (i["placedAt"].S, i["orderId"].S))];
            if (seen.Count >= 3 || FidelityTime.UtcNow > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen.SequenceEqual([("2026-01-15", "o-1"), ("2026-02-07", "o-2"), ("2026-03-01", "o-3")]),
            $"the GSI query for store 'north' returned {Py.Repr(seen)}, expected its three orders by placedAt");
    }
}
