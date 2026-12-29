// Translated from behavioral/dynamodb/check_search_vectors_partition_key_condition_outside_top_level_equality_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-partition-key-condition-outside-top-level-equality-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsPartitionKeyConditionOutsideTopLevelEqualityRejected
{
    private const string Check = "search-vectors-partition-key-condition-outside-top-level-equality-rejected";
    private const string Index = "vi-tenant";

    // pk -> (embedding, tenant, colour)
    private static readonly (string Pk, double[] Vec, string Tenant, string Colour)[] Rows =
    [
        ("k1", [1.0, 0.0, 0.0], "north", "red"),
        ("k2", [0.0, 1.0, 0.0], "north", "blue"),
        ("k3", [0.0, 0.0, 1.0], "north", "green"),
        ("k4", [1.0, 1.0, 0.0], "south", "red"),
    ];

    /// <summary>
    /// On a vector index with a partition key, the key condition must be one top-level equality:
    /// placing it inside OR, using IN on it, or naming it twice is refused with ValidationException.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchFilterReference.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-partition-key-condition-outside-top-level-equality-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var left = ctx.TimeLeftSeconds;
        var table = FidelityContext.UniqueName("sim2real-vshashpos-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 3,
                DistanceFunction = VectorDistanceFunction.EUCLIDEAN,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [PartitionKey("tenant"), InlineFilter("colour")],
            },
            ("pk", ScalarAttributeType.S),
            ("tenant", ScalarAttributeType.S),
            ("colour", ScalarAttributeType.S));
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.AwaitBuilt(
            table,
            Math.Max(30.0, Math.Min(300.0, left - 120)),
            statuses => $"table, vector indexes {statuses}: not ACTIVE in time");

        foreach (var (pk, vec, tenant, colour) in Rows)
        {
            await ddb.PutItemAsync(table, Item(
                ("pk", S(pk)), ("vec", L([.. Floats(vec)])),
                ("tenant", S(tenant)), ("colour", S(colour))));
        }

        var names = Names(("#t", "tenant"), ("#c", "colour"));
        var values = Item((":t", S("north")), (":r", S("red")), (":g", S("green")));

        SearchVectorsRequest Search(string expr, Dictionary<string, AttributeValue> vals) => new()
        {
            TableName = table,
            IndexName = Index,
            TopK = 10,
            SearchVector = Floats(0.5, 0.5, 0.5),
            SearchConditionExpression = expr,
            ExpressionAttributeNames = names.Where(n => expr.Contains(n.Key, StringComparison.Ordinal)).ToDictionary(),
            ExpressionAttributeValues = vals,
        };

        async Task<(string? Code, string? Message)> Refused(string expr, params (string, AttributeValue)[] vals) =>
            (await Refusal(
                () => ddb.SearchVectorsAsync(Search(expr, Item(vals))),
                answer => $"expected the search to be refused, it returned {answer}")).CodeAndMessage();

        const string accepted = "#t = :t AND (#c = :r OR #c = :g)";
        string[] want = ["k1", "k3"];
        var end = FidelityTime.UtcNow + TimeSpan.FromSeconds(120.0);
        HashSet<string> got;
        while (true)
        {
            got = [.. await ddb.SearchedKeys(Search(accepted, values), "pk")];
            if (got.SetEquals(want) || FidelityTime.UtcNow > end)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.5));
        }

        Ensure(
            got.SetEquals(want),
            $"{Py.Repr(accepted)} returned {Py.Repr(Sorted(got))}, expected {Py.Repr(Sorted(want))}");

        var placement = (
            "ValidationException",
            "SearchConditionExpression must use = on the HASH attribute, not inside OR or NOT; " +
            "HASH attribute: tenant");
        var insideOr = await Refused("#t = :t OR #c = :r", (":t", values[":t"]), (":r", values[":r"]));
        Ensure(insideOr == placement, $"the key condition inside OR was refused with {Py.Repr(insideOr)}");

        var inOnKey = await Refused("#t IN (:t) AND #c = :r", (":t", values[":t"]), (":r", values[":r"]));
        Ensure(inOnKey == placement, $"IN on the partition key was refused with {Py.Repr(inOnKey)}");

        var twice = await Refused("#t = :t AND #t = :u", (":t", values[":t"]), (":u", S("south")));
        Ensure(
            twice == (
                "ValidationException",
                "SearchConditionExpression must contain only one condition on the HASH attribute; " +
                "to search more than one HASH value, make one SearchVectors call for each value"),
            $"two conditions on the partition key were refused with {Py.Repr(twice)}");

        var single = (await ddb.SearchedKeys(
            Search("#t = :t AND #c = :r", Item((":t", values[":t"]), (":r", values[":r"]))),
            "pk")).ToHashSet();
        Ensure(
            single.SetEquals(["k1"]),
            $"the top-level key equality with one filter returned {Py.Repr(Sorted(single))}");
    }
}
