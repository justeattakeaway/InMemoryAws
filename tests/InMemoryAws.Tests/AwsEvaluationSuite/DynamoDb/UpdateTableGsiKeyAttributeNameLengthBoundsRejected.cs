// Translated from behavioral/dynamodb/check_update_table_gsi_key_attribute_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-key-attribute-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiKeyAttributeNameLengthBoundsRejected
{
    private const string Check = "update-table-gsi-key-attribute-name-length-bounds-rejected";

    /// <summary>
    /// A new GSI's key attribute name may be 1 to 255 characters: 256 characters, 256 UTF-8 bytes
    /// or an empty name is refused and adds no index, while a 255-character sort key builds one that
    /// orders its items by that attribute.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-key-attribute-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // boto3 refuses an empty name before sending it; the .NET SDK sends it, so the service's
        // own answer is what is graded through the ordinary client.
        var raw = ddb;
        var table = FidelityContext.UniqueName("sim2real-behav-gsikey-");
        var index = FidelityContext.UniqueName("by-zone-rank-");
        var left = ctx.TimeLeftSeconds is var l and > 0 ? l : 900.0;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Min(IndexWaitS, Math.Max(60.0, left - 120.0)));
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => Drop(ddb, table));
        await WaitSettled(ddb, table, deadline);

        var rows = new[] { ("crate-a", "30"), ("crate-b", "10"), ("crate-c", "20") };
        foreach (var (pk, rank) in rows)
        {
            await ddb.PutItemAsync(table, Item(("pk", S(pk)), (Zone, S("north")), (RankAtLimit, N(rank))));
        }

        await ddb.PutItemAsync(table, Item(("pk", S("crate-x")), (Zone, S("north"))));

        static string Accepted(string answer) => $"the index create was expected to be refused, but AWS answered {answer}";

        var got = await RefusedWith(() => ddb.UpdateTableAsync(IndexCreate(table, index, RankOverLimit, RankAtLimit)), Accepted);
        var want = ("ValidationException", LengthViolation(RankOverLimit, 2, "less than or equal to 255"));
        Ensure(Py.Equal(got, want), $"a 256-character sort key name gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = await RefusedWith(() => raw.UpdateTableAsync(IndexCreate(table, index, EmptyName, RankAtLimit)), Accepted);
        want = ("ValidationException", LengthViolation(EmptyName, 2, "greater than or equal to 1"));
        Ensure(Py.Equal(got, want), $"an empty sort key name gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = await RefusedWith(() => ddb.UpdateTableAsync(IndexCreate(table, index, RankWideUtf8, RankWideUtf8)), Accepted);
        want = ("ValidationException", "Attribute name size has exceeded the maximum size (in utf-8 bytes) of 255");
        Ensure(Py.Equal(got, want), $"a 256-byte sort key name gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var unchanged = await WaitSettled(ddb, table, deadline);
        Ensure(
            unchanged.GlobalSecondaryIndexes is not { Count: > 0 },
            $"refused creates left indexes {Py.Repr(unchanged.GlobalSecondaryIndexes?.Select(g => g.IndexName).ToList())}");

        await ddb.UpdateTableAsync(IndexCreate(table, index, RankAtLimit, RankAtLimit));
        var built = await WaitSettled(ddb, table, deadline);
        var schemas = (built.GlobalSecondaryIndexes ?? [])
            .Select(g => g.KeySchema.Select(k => (k.AttributeName, k.KeyType.Value)).ToList())
            .ToList();
        Ensure(
            schemas.Count == 1 && Py.Equal(schemas[0], new[] { (Zone, "HASH"), (RankAtLimit, "RANGE") }),
            $"the table's index key schemas are {Py.Repr(schemas)}");

        // An index backfills asynchronously; poll until every ranked item is readable through it.
        string[] expected = ["crate-b", "crate-c", "crate-a"];
        List<string> order;
        while (true)
        {
            var items = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                KeyConditionExpression = "#z = :z AND #r > :floor",
                ExpressionAttributeNames = Names(("#z", Zone), ("#r", RankAtLimit)),
                ExpressionAttributeValues = Item((":z", S("north")), (":floor", N("0"))),
            })).Items;
            order = [.. items.Select(i => i["pk"].S)];
            if (order.Count >= expected.Length || FidelityTime.UtcNow > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(
            Py.Equal(order, expected),
            $"the index returned {Py.Repr(order)}; expected the ranked items ascending by rank, {Py.Repr(expected)}");
    }

    private const string Zone = "zone";
    private const double IndexWaitS = 1500;
    private static readonly string RankAtLimit = new('r', 255);
    private static readonly string RankOverLimit = new('r', 256);
    private static readonly string RankWideUtf8 = new('é', 128);

    // A field, so the SDK's analyzers don't refuse the literal empty name the check sends.
    private static readonly string EmptyName = string.Empty;

    private static string LengthViolation(string value, int position, string bound) =>
        $"1 validation error detected: Value '{value}' at" +
        $" 'globalSecondaryIndexUpdates.1.member.create.keySchema.{position}.member.attributeName'" +
        $" failed to satisfy constraint: Member must have length {bound}";

    private static UpdateTableRequest IndexCreate(string table, string index, string rankName, string definedRank) => new()
    {
        TableName = table,
        AttributeDefinitions =
        [
            new AttributeDefinition("pk", ScalarAttributeType.S),
            new AttributeDefinition(Zone, ScalarAttributeType.S),
            new AttributeDefinition(definedRank, ScalarAttributeType.N),
        ],
        GlobalSecondaryIndexUpdates =
        [
            new GlobalSecondaryIndexUpdate
            {
                Create = new CreateGlobalSecondaryIndexAction
                {
                    IndexName = index,
                    KeySchema = [new KeySchemaElement(Zone, KeyType.HASH), new KeySchemaElement(rankName, KeyType.RANGE)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            },
        ],
    };

    /// <summary>DescribeTable once the table and every index on it are ACTIVE.</summary>
    private static async Task<TableDescription> WaitSettled(IAmazonDynamoDB ddb, string table, DateTimeOffset deadline)
    {
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var statuses = new List<string?> { desc.TableStatus?.Value };
            statuses.AddRange((desc.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value));
            if (statuses.All(s => s == "ACTIVE"))
            {
                return desc;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table and indexes still {Py.Repr(statuses)} at the deadline");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Delete the table once no index on it is mid-change, which DeleteTable refuses.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string table)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexWaitS);
        try
        {
            while ((await ddb.DescribeTableAsync(table)).Table.GlobalSecondaryIndexes?.Any(g => g.IndexStatus?.Value != "ACTIVE") == true)
            {
                Ensure(FidelityTime.UtcNow < deadline, $"an index on {table} never settled before delete");
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }

            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 120);
    }
}
