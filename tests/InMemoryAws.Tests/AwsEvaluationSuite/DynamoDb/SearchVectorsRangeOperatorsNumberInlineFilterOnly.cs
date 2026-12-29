// Translated from behavioral/dynamodb/check_search_vectors_range_operators_number_inline_filter_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-range-operators-number-inline-filter-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsRangeOperatorsNumberInlineFilterOnly
{
    private const string Check = "search-vectors-range-operators-number-inline-filter-only";
    private static readonly (string Key, int Weight, string Wood)[] Rows =
        [("r1", 3, "ash"), ("r2", 8, "birch"), ("r3", 13, "cedar"), ("r4", 21, "elm")];

    /// <summary>
    /// Range comparators in SearchConditionExpression select by value on a Number inline filter,
    /// and the same comparators on a String inline filter are refused naming operator and type.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-range-operators-number-inline-filter-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-vrg-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = "weight-vectors",
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 2,
                DistanceFunction = VectorDistanceFunction.EUCLIDEAN,
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                SearchSchema = [InlineFilter("weight"), InlineFilter("wood")],
            },
            ("pk", ScalarAttributeType.S),
            ("weight", ScalarAttributeType.N),
            ("wood", ScalarAttributeType.S));
        ctx.OnCleanup(DropTableOnceAccepted(ddb, table, attempts: 10, maxPause: 30, waitMaxAttempts: 100));
        await ddb.AwaitBuilt(table, Math.Min(300.0, ctx.TimeLeftSeconds / 2), statuses => $"table, index {statuses}");

        foreach (var (n, (key, weight, wood)) in Rows.Index())
        {
            await ddb.PutItemAsync(table, Item(
                ("pk", S(key)),
                ("weight", N(weight.ToString(CultureInfo.InvariantCulture))),
                ("wood", S(wood)),
                ("vec", L([.. Floats(n, 2)]))));
        }

        SearchVectorsRequest Search(string? expr = null, Dictionary<string, AttributeValue>? values = null) => new()
        {
            TableName = table,
            IndexName = "weight-vectors",
            TopK = 10,
            SearchVector = Floats(0, 0),
            SearchConditionExpression = expr,
            ExpressionAttributeValues = values,
        };

        var every = Rows.Select(r => r.Key).ToHashSet();
        HashSet<string> seen = [];
        var settleBy = FidelityTime.UtcNow + TimeSpan.FromSeconds(180);
        while (FidelityTime.UtcNow < settleBy)
        {
            seen = [.. await ddb.SearchedKeys(Search(), "pk")];
            if (seen.SetEquals(every))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen.SetEquals(every), $"unfiltered search never returned every written item: {Py.Repr(Sorted(seen))}");

        (string Expr, Dictionary<string, AttributeValue> Values, string[] Expected)[] cases =
        [
            ("weight > :a", Item((":a", N("8"))), ["r3", "r4"]),
            ("weight < :a", Item((":a", N("8"))), ["r1"]),
            ("weight <= :a", Item((":a", N("8"))), ["r1", "r2"]),
            ("weight >= :a", Item((":a", N("21"))), ["r4"]),
            ("weight BETWEEN :a AND :b", Item((":a", N("8")), (":b", N("13"))), ["r2", "r3"]),
        ];
        foreach (var (expr, values, expected) in cases)
        {
            var got = (await ddb.SearchedKeys(Search(expr, values), "pk")).ToHashSet();
            Ensure(got.SetEquals(expected), $"{Py.Repr(expr)} with {Py.Repr(values)} returned {Py.Repr(Sorted(got))}");
        }

        foreach (var (expr, op, values) in new[]
        {
            ("wood > :a", ">", Item((":a", S("birch")))),
            ("wood < :a", "<", Item((":a", S("birch")))),
            ("wood <= :a", "<=", Item((":a", S("birch")))),
            ("wood >= :a", ">=", Item((":a", S("birch")))),
            ("wood BETWEEN :a AND :b", "BETWEEN", Item((":a", S("ash")), (":b", S("cedar")))),
        })
        {
            var err = await Refusal(
                () => ddb.SearchVectorsAsync(Search(expr, values)),
                answer => $"{Py.Repr(expr)} on a String inline filter: accepted, expected a refusal: {answer}");
            Ensure(err.Code == "ValidationException", $"{Py.Repr(expr)}: got {err}");
            var expectedMsg =
                "SearchConditionExpression allows this operator only on Number (N) attributes; " +
                $"operator: {op}, attribute: wood, attribute type: S";
            Ensure(err.Message == expectedMsg, $"{Py.Repr(expr)}: message {Py.Repr(err.Message)}");
        }
    }
}
