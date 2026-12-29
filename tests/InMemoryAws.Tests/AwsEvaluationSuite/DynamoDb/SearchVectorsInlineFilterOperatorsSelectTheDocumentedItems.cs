// Translated from behavioral/dynamodb/check_search_vectors_inline_filter_operators_select_the_documented_items.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-inline-filter-operators-select-the-documented-items</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsInlineFilterOperatorsSelectTheDocumentedItems
{
    private const string Check = "search-vectors-inline-filter-operators-select-the-documented-items";
    private const string Index = "by-embedding";
    private const int Dims = 3;

    // Each shelf holds a weight (Number inline filter) except "loose", which leaves it out.
    private static readonly (string Shelf, int? Weight)[] Shelves = [("s-0", 5), ("s-1", 15), ("s-2", 25), ("s-3", 35), ("loose", null)];

    /// <summary>
    /// A Number INLINE_FILTER takes &lt;&gt;, IN, &gt;= and an inclusive BETWEEN in SearchConditionExpression;
    /// each search returns exactly the items the operator selects, and &lt;&gt; also matches the item
    /// that lacks the attribute.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchWorkingWith.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_SearchSchemaElement.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-inline-filter-operators-select-the-documented-items")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-vecfilter-");
        var left = ctx.TimeLeftSeconds;

        await ddb.CreateVectorTable(
            table,
            table,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                Dimensions = Dims,
                DistanceFunction = VectorDistanceFunction.COSINE,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [InlineFilter("weight")],
            },
            ("shelf", ScalarAttributeType.S),
            ("weight", ScalarAttributeType.N));
        ctx.OnCleanup(DropTable(ddb, table));
        await PollEverySecond(
            () => ddb.IndexStatus(table),
            s => s.Table == "ACTIVE" && s.VectorIndexes.SequenceEqual(["ACTIVE"]),
            Math.Max(30.0, left - 120),
            "table and vector index ACTIVE");

        foreach (var (n, (shelf, weight)) in Shelves.Index())
        {
            var item = Item(("shelf", S(shelf)), ("embedding", L([.. Floats(1, n + 1, 0)])));
            if (weight is { } w)
            {
                item["weight"] = N(w.ToString(CultureInfo.InvariantCulture));
            }

            await ddb.PutItemAsync(table, item);
        }

        // The index is updated asynchronously: wait until the unfiltered search sees every item.
        var everything = await PollEverySecond(
            () => Search(ddb, table),
            s => s.Count == Shelves.Length,
            Math.Max(30.0, left - 150),
            "every item searchable");
        Ensure(
            everything.SequenceEqual(Sorted(Shelves.Select(s => s.Shelf))),
            $"unfiltered search returned {Py.Repr(everything)}");

        var between = await Search(ddb, table, "weight BETWEEN :lo AND :hi", (":lo", N("15")), (":hi", N("25")));
        Ensure(between.SequenceEqual(["s-1", "s-2"]), $"BETWEEN 15 AND 25 (inclusive) returned {Py.Repr(between)}");

        var atLeast = await Search(ddb, table, "weight >= :w", (":w", N("25")));
        Ensure(atLeast.SequenceEqual(["s-2", "s-3"]), $"weight >= 25 returned {Py.Repr(atLeast)}");

        var members = await Search(ddb, table, "weight IN (:a, :b)", (":a", N("5")), (":b", N("35")));
        Ensure(members.SequenceEqual(["s-0", "s-3"]), $"weight IN (5, 35) returned {Py.Repr(members)}");

        var others = await Search(ddb, table, "weight <> :w", (":w", N("15")));
        Ensure(
            others.SequenceEqual(["loose", "s-0", "s-2", "s-3"]),
            $"weight <> 15 returned {Py.Repr(others)}; expected every other item, the one without weight too");
    }

    private static async Task<List<string>> Search(
        IAmazonDynamoDB ddb, string table, string? condition = null, params (string Name, AttributeValue Value)[] values)
    {
        var request = new SearchVectorsRequest { TableName = table, IndexName = Index, TopK = 10, SearchVector = Floats(1, 0, 0) };
        if (condition is not null)
        {
            request.SearchConditionExpression = condition;
            request.ExpressionAttributeValues = Item(values);
        }

        return Sorted(await ddb.SearchedKeys(request, "shelf"));
    }
}
