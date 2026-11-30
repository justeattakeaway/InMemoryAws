// Translated from behavioral/dynamodb/check_create_table_lsi_projection_type_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-lsi-projection-type-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableLsiProjectionTypeOutsideEnumRejected
{
    private const string Check = "create-table-lsi-projection-type-outside-enum-rejected";

    private static CreateTableRequest TableSpec(string name, string projectionType) => new()
    {
        TableName = name,
        BillingMode = BillingMode.PAY_PER_REQUEST,
        AttributeDefinitions =
        [
            new("player", ScalarAttributeType.S),
            new("match", ScalarAttributeType.S),
            new("score", ScalarAttributeType.N),
        ],
        KeySchema = [new("player", KeyType.HASH), new("match", KeyType.RANGE)],
        LocalSecondaryIndexes =
        [
            new LocalSecondaryIndex
            {
                IndexName = "player-by-score",
                KeySchema = [new("player", KeyType.HASH), new("score", KeyType.RANGE)],
                Projection = new Projection { ProjectionType = projectionType },
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>
    /// An LSI ProjectionType outside ALL/INCLUDE/KEYS_ONLY refuses the CreateTable; the KEYS_ONLY
    /// twin's index answers with key attributes only, and fetches the rest only when asked to.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-lsi-projection-type-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var refused = FidelityContext.UniqueName("sim2real-ddb-lsipt-bad-");
        var twin = FidelityContext.UniqueName("sim2real-ddb-lsipt-ok-");
        // Registered first so a target that wrongly accepts the refused spec still removes the table.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 150));
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(TableSpec(refused, "KEYS")),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'KEYS' at "
            + "'localSecondaryIndexes.1.member.projection.projectionType' failed to satisfy "
            + "constraint: Member must satisfy enum value set: [ALL, INCLUDE, KEYS_ONLY]"),
            $"an LSI ProjectionType of 'KEYS' answered {Py.Repr(got)}");
        var missing = await ddb.DescribeTableRefusal(refused);
        Ensure(missing == DynamoDbTableChecks.TableNotFound(refused), $"after the refused CreateTable, DescribeTable answered {Py.Repr(missing)}");

        await ddb.CreateTableAsync(TableSpec(twin, "KEYS_ONLY"));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, twin, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(twin, delaySeconds: 2, maxAttempts: 120);
        var lsis = (await ddb.DescribeTableAsync(twin)).Table.LocalSecondaryIndexes;
        var projections = lsis.ToDictionary(i => i.IndexName, i => (object?)DynamoDbTableChecks.ProjectionDict(i.Projection), StringComparer.Ordinal);
        var wantProjections = new Dictionary<string, object?>
        {
            ["player-by-score"] = new Dictionary<string, object?> { ["ProjectionType"] = "KEYS_ONLY" },
        };
        Ensure(Py.Equal(projections, wantProjections), $"the twin's LSI projection came back as {Py.Repr(projections)}");

        foreach (var (match, score, venue) in new[] { ("m-a", "70", "Arena"), ("m-b", "15", "Field"), ("m-c", "42", "Dome") })
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = twin,
                Item = Item(("player", S("p1")), ("match", S(match)), ("score", N(score)), ("venue", S(venue))),
            });
        }

        var projected = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = twin,
            IndexName = "player-by-score",
            ConsistentRead = true,
            KeyConditionExpression = "player = :p",
            ExpressionAttributeValues = Item((":p", S("p1"))),
        })).Items;
        var rows = projected.Select(i => (i["score"].N, i["match"].S, DynamoDbItemChecks.Sorted(i.Keys))).ToList();
        (string, string, List<string>)[] wantRows =
        [
            ("15", "m-b", ["match", "player", "score"]),
            ("42", "m-c", ["match", "player", "score"]),
            ("70", "m-a", ["match", "player", "score"]),
        ];
        Ensure(Py.Equal(rows, wantRows), $"the KEYS_ONLY LSI query returned {Py.Repr(rows)}, expected key attributes only, by score");

        // An LSI may fetch unprojected attributes from the base table when every attribute is asked for.
        var fetched = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = twin,
            IndexName = "player-by-score",
            ConsistentRead = true,
            Select = Select.ALL_ATTRIBUTES,
            KeyConditionExpression = "player = :p AND score > :min",
            ExpressionAttributeValues = Item((":p", S("p1")), (":min", N("40"))),
        })).Items;
        var venues = fetched.Select(i => (i["match"].S, i.TryGetValue("venue", out var v) ? v.S : null)).ToList();
        Ensure(venues.SequenceEqual([("m-c", "Dome"), ("m-a", "Arena")]),
            $"an ALL_ATTRIBUTES query on the KEYS_ONLY LSI returned {Py.Repr(venues)}");
    }
}
