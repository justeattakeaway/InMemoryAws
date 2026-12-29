// Translated from behavioral/dynamodb/check_search_vectors_inline_filter_missing_attribute_matches_inequality_and_not.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-inline-filter-missing-attribute-matches-inequality-and-not</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsInlineFilterMissingAttributeMatchesInequalityAndNot
{
    private const string Check = "search-vectors-inline-filter-missing-attribute-matches-inequality-and-not";
    private const string Index = "catalog-vec";
    private static readonly double[] Origin = [0.0, 0.0, 1.0];

    // pk -> (brand or null for an item that lacks it, vector)
    private static readonly (string Pk, string? Brand, double[] Vec)[] Items =
    [
        ("item-a", "acme", [0.1, 0.0, 1.0]),
        ("item-b", "bravo", [0.2, 0.0, 1.0]),
        ("item-c", "cirque", [0.3, 0.0, 1.0]),
        ("item-d", null, [0.4, 0.0, 1.0]),
    ];

    /// <summary>
    /// In SearchVectors, = and IN skip an item lacking the INLINE_FILTER attribute while &lt;&gt; and NOT
    /// match it, attribute_exists excludes it, and OR joins two filter conditions.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchFilterReference.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-inline-filter-missing-attribute-matches-inequality-and-not")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbvec-missing-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = Origin.Length,
                DistanceFunction = VectorDistanceFunction.EUCLIDEAN,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [InlineFilter("brand")],
            },
            ("pk", ScalarAttributeType.S),
            ("brand", ScalarAttributeType.S));
        ctx.OnCleanup(DropTableWhenBuilt(ctx, ddb, table, $"table {table} never settled before delete"));
        await ddb.AwaitBuilt(table, CapSeconds(ctx, 600.0), desc => $"the vector table never became ACTIVE: {desc}");

        foreach (var (pk, brand, vec) in Items)
        {
            var item = Item(("pk", S(pk)), ("vec", L([.. Floats(vec)])));
            if (brand is not null)
            {
                item["brand"] = S(brand);
            }

            await ddb.PutItemAsync(table, item);
        }

        // Items reach the index asynchronously; poll until every one is searchable.
        var end = FidelityTime.UtcNow + TimeSpan.FromSeconds(CapSeconds(ctx, 120.0));
        var seen = await Hits(ddb, table);
        while (!seen.SetEquals(Items.Select(i => i.Pk)))
        {
            Ensure(FidelityTime.UtcNow < end, $"the unfiltered search never returned all items: {Py.Repr(Sorted(seen))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            seen = await Hits(ddb, table);
        }

        var acme = Item((":x", S("acme")));
        (string Expr, Dictionary<string, AttributeValue>? Values, string[] Want)[] cases =
        [
            ("#b = :x", acme, ["item-a"]),
            ("#b <> :x", acme, ["item-b", "item-c", "item-d"]),
            ("NOT (#b = :x)", acme, ["item-b", "item-c", "item-d"]),
            ("#b <> :x AND attribute_exists(#b)", acme, ["item-b", "item-c"]),
            ("attribute_not_exists(#b)", null, ["item-d"]),
            ("#b IN (:x, :y)", acme.Plus((":y", S("bravo"))), ["item-a", "item-b"]),
            ("#b = :x OR #b = :z", acme.Plus((":z", S("cirque"))), ["item-a", "item-c"]),
        ];
        var got = new Dictionary<string, HashSet<string>>();
        foreach (var (expr, values, _) in cases)
        {
            got[expr] = await Hits(ddb, table, expr, values);
        }

        var wrong = cases.Where(c => !got[c.Expr].SetEquals(c.Want)).ToDictionary(
            c => c.Expr,
            c => new Dictionary<string, List<string>> { ["got"] = Sorted(got[c.Expr]), ["want"] = Sorted(c.Want) });
        Ensure(wrong.Count == 0, $"these conditions selected the wrong items: {Py.Repr(wrong)}");
    }

    private static async Task<HashSet<string>> Hits(
        IAmazonDynamoDB ddb, string table, string? expression = null, Dictionary<string, AttributeValue>? values = null)
    {
        var request = new SearchVectorsRequest { TableName = table, IndexName = Index, TopK = 10, SearchVector = Floats(Origin) };
        if (expression is not null)
        {
            request.SearchConditionExpression = expression;
            request.ExpressionAttributeNames = Names(("#b", "brand"));
            if (values is not null)
            {
                request.ExpressionAttributeValues = values;
            }
        }

        return [.. await ddb.SearchedKeys(request, "pk")];
    }
}
