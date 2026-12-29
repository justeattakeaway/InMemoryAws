// Translated from behavioral/dynamodb/check_search_vectors_inline_filter_boolean_combinations_under_partition_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-inline-filter-boolean-combinations-under-partition-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsInlineFilterBooleanCombinationsUnderPartitionKey
{
    private const string Check = "search-vectors-inline-filter-boolean-combinations-under-partition-key";
    private static readonly (string Key, string Zone, int Tier, string Coat)[] Rows =
    [
        ("m1", "east", 2, "matte"),
        ("m2", "east", 4, "gloss"),
        ("m3", "east", 6, "matte"),
        ("m4", "east", 8, "gloss"),
        ("m5", "west", 4, "matte"),
    ];

    /// <summary>
    /// Under a vector index partition key, AND, OR and NOT over inline filters combine as boolean
    /// logic: each search returns exactly the partition's items the whole condition admits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-inline-filter-boolean-combinations-under-partition-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-vbc-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = "zone-vectors",
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 2,
                DistanceFunction = VectorDistanceFunction.EUCLIDEAN,
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                SearchSchema = [PartitionKey("zone"), InlineFilter("tier"), InlineFilter("coat")],
            },
            ("pk", ScalarAttributeType.S),
            ("zone", ScalarAttributeType.S),
            ("tier", ScalarAttributeType.N),
            ("coat", ScalarAttributeType.S));
        ctx.OnCleanup(DropTableOnceAccepted(ddb, table, attempts: 10, maxPause: 30, waitMaxAttempts: 100));
        await ddb.AwaitBuilt(table, Math.Min(300.0, ctx.TimeLeftSeconds / 2), statuses => $"table, index {statuses}");

        foreach (var (n, (key, zone, tier, coat)) in Rows.Index())
        {
            await ddb.PutItemAsync(table, Item(
                ("pk", S(key)),
                ("zone", S(zone)),
                ("tier", N(tier.ToString(CultureInfo.InvariantCulture))),
                ("coat", S(coat)),
                ("vec", L([.. Floats(n, 3)]))));
        }

        async Task<HashSet<string>> Search(string expr, params (string Name, AttributeValue Value)[] values) =>
            [.. await ddb.SearchedKeys(
                new SearchVectorsRequest
                {
                    TableName = table,
                    IndexName = "zone-vectors",
                    TopK = 10,
                    SearchVector = Floats(0, 0),
                    SearchConditionExpression = expr.Length > 0 ? $"#z = :z AND {expr}" : "#z = :z",
                    ExpressionAttributeNames = Names(("#z", "zone")),
                    ExpressionAttributeValues = Item((":z", S("east"))).Plus(values),
                },
                "pk")];

        var east = Rows.Where(row => row.Zone == "east").Select(row => row.Key).ToHashSet();
        HashSet<string> seen = [];
        var settleBy = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        while (FidelityTime.UtcNow < settleBy)
        {
            seen = await Search("");
            if (seen.SetEquals(east))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(
            seen.SetEquals(east),
            $"the east partition never returned exactly {Py.Repr(Sorted(east))}: {Py.Repr(Sorted(seen))}");

        (string Expr, (string, AttributeValue)[] Values, string[] Expected)[] cases =
        [
            ("coat = :f AND tier > :n", [(":f", S("matte")), (":n", N("2"))], ["m3"]),
            ("(coat = :f OR tier = :n)", [(":f", S("matte")), (":n", N("8"))], ["m1", "m3", "m4"]),
            ("NOT coat = :f", [(":f", S("matte"))], ["m2", "m4"]),
            ("NOT (coat = :f OR tier < :n)", [(":f", S("gloss")), (":n", N("3"))], ["m3"]),
        ];
        foreach (var (expr, values, expected) in cases)
        {
            var got = await Search(expr, values);
            Ensure(got.SetEquals(expected), $"zone = east AND {Py.Repr(expr)} returned {Py.Repr(Sorted(got))}");
        }
    }
}
