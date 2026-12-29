// Translated from behavioral/dynamodb/check_search_vectors_number_inline_filter_range_and_between_inclusive.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-number-inline-filter-range-and-between-inclusive</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsNumberInlineFilterRangeAndBetweenInclusive
{
    private const string Check = "search-vectors-number-inline-filter-range-and-between-inclusive";
    private const string Index = "price-vec";
    private static readonly double[] Query = [1.0, 1.0];
    private static readonly (string Sku, int Price)[] Prices = [("sku-10", 10), ("sku-20", 20), ("sku-30", 30), ("sku-40", 40)];

    /// <summary>
    /// SearchVectors filters a Number INLINE_FILTER with &lt;, &lt;=, &gt; and &gt;=, and with BETWEEN, which
    /// includes both bounds and with equal bounds matches the one value.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchFilterReference.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-number-inline-filter-range-and-between-inclusive")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbvec-range-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                Dimensions = Query.Length,
                DistanceFunction = VectorDistanceFunction.DOT_PRODUCT,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [InlineFilter("price")],
            },
            ("sku", ScalarAttributeType.S),
            ("price", ScalarAttributeType.N));
        ctx.OnCleanup(DropTableWhenBuilt(ctx, ddb, table, $"table {table} still building before delete"));
        await ddb.AwaitBuilt(table, CapSeconds(ctx, 600.0), desc => $"the vector table never became ACTIVE: {desc}");

        foreach (var (sku, price) in Prices)
        {
            await ddb.PutItemAsync(table, Item(
                ("sku", S(sku)),
                ("price", N(price.ToString(CultureInfo.InvariantCulture))),
                ("embedding", L([.. Floats(price / 10.0, 1.0)]))));
        }

        var end = FidelityTime.UtcNow + TimeSpan.FromSeconds(CapSeconds(ctx, 120.0));
        var seen = await Search(ddb, table);
        while (!seen.SetEquals(Prices.Select(p => p.Sku)))
        {
            Ensure(FidelityTime.UtcNow < end, $"the unfiltered search never returned every sku: {Py.Repr(Sorted(seen))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            seen = await Search(ddb, table);
        }

        static List<string> Priced(Func<int, bool> test) => Sorted(Prices.Where(p => test(p.Price)).Select(p => p.Sku));

        (string Expr, Dictionary<string, int> Bounds, List<string> Want)[] cases =
        [
            ("#p > :a", new() { [":a"] = 20 }, Priced(p => p > 20)),
            ("#p >= :a", new() { [":a"] = 20 }, Priced(p => p >= 20)),
            ("#p < :a", new() { [":a"] = 30 }, Priced(p => p < 30)),
            ("#p <= :a", new() { [":a"] = 30 }, Priced(p => p <= 30)),
            ("#p BETWEEN :a AND :b", new() { [":a"] = 20, [":b"] = 30 }, Priced(p => p is >= 20 and <= 30)),
            ("#p BETWEEN :a AND :b", new() { [":a"] = 40, [":b"] = 40 }, Priced(p => p == 40)),
        ];
        var wrong = new Dictionary<string, object?>();
        foreach (var (expr, bounds, want) in cases)
        {
            var got = await Search(ddb, table, expr, bounds);
            if (!got.SetEquals(want))
            {
                wrong[$"{expr} {Py.Repr(bounds)}"] = new Dictionary<string, List<string>> { ["got"] = Sorted(got), ["want"] = want };
            }
        }

        Ensure(wrong.Count == 0, $"these Number conditions selected the wrong skus: {Py.Repr(wrong)}");
    }

    private static async Task<HashSet<string>> Search(
        IAmazonDynamoDB ddb, string table, string? expression = null, Dictionary<string, int>? bounds = null)
    {
        var request = new SearchVectorsRequest { TableName = table, IndexName = Index, TopK = 10, SearchVector = Floats(Query) };
        if (expression is not null)
        {
            request.SearchConditionExpression = expression;
            request.ExpressionAttributeNames = Names(("#p", "price"));
            request.ExpressionAttributeValues = Item([.. bounds!.Select(b => (b.Key, N(b.Value.ToString(CultureInfo.InvariantCulture))))]);
        }

        return [.. await ddb.SearchedKeys(request, "sku")];
    }
}
