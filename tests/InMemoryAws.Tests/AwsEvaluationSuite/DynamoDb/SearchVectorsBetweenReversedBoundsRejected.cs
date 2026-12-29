// Translated from behavioral/dynamodb/check_search_vectors_between_reversed_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-between-reversed-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsBetweenReversedBoundsRejected
{
    private const string Check = "search-vectors-between-reversed-bounds-rejected";
    private const string Index = "by-reading";

    /// <summary>
    /// A Number inline filter's BETWEEN needs its lower bound first: reading BETWEEN 10 AND 30
    /// returns the item in range, while BETWEEN 30 AND 10 is refused with ValidationException.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/VectorSearchWorkingWith.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-between-reversed-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-vecbtw-");
        var left = ctx.TimeLeftSeconds;

        await ddb.CreateVectorTable(
            table,
            table,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "signal" },
                Dimensions = 2,
                DistanceFunction = VectorDistanceFunction.EUCLIDEAN,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [InlineFilter("reading")],
            },
            ("probe", ScalarAttributeType.S),
            ("reading", ScalarAttributeType.N));
        ctx.OnCleanup(DropTable(ddb, table));
        await PollEverySecond(
            () => ddb.IndexStatus(table),
            s => s.Table == "ACTIVE" && s.VectorIndexes.SequenceEqual(["ACTIVE"]),
            Math.Max(30.0, left - 120),
            "table and vector index ACTIVE");

        foreach (var (probe, reading, vec) in new[]
        {
            ("p-low", 5, new double[] { 1, 0 }), ("p-mid", 20, [0, 1]),
            ("p-high", 40, [1, 1]),
        })
        {
            await ddb.PutItemAsync(table, Item(
                ("probe", S(probe)),
                ("reading", N(reading.ToString(CultureInfo.InvariantCulture))),
                ("signal", L([.. Floats(vec)]))));
        }

        SearchVectorsRequest Between(string lo, string hi) => new()
        {
            TableName = table,
            IndexName = Index,
            TopK = 5,
            SearchVector = Floats(0, 0),
            SearchConditionExpression = "reading BETWEEN :lo AND :hi",
            ExpressionAttributeValues = Item((":lo", N(lo)), (":hi", N(hi))),
        };

        // Positive control: the same expression with the bounds in order; the index fills
        // asynchronously, so the in-range item is polled for.
        var found = await PollEverySecond(
            () => ddb.SearchedKeys(Between("10", "30"), "probe"),
            keys => keys.Count > 0,
            Math.Max(30.0, left - 150),
            "the in-range item searchable");
        Ensure(found.SequenceEqual(["p-mid"]), $"reading BETWEEN 10 AND 30 returned {Py.Repr(found)}");

        var (low, high) = ("30", "10");
        var got = (await Refusal(
            () => ddb.SearchVectorsAsync(Between(low, high)),
            result => $"expected a refusal, but the call succeeded: {result}")).CodeAndMessage();
        var want = (
            "ValidationException",
            "Invalid SearchConditionExpression: The BETWEEN operator requires upper bound to be " +
            "greater than or equal to lower bound; lower bound operand: AttributeValue: " +
            $"{{N:{low}}}, upper bound operand: AttributeValue: {{N:{high}}}");
        Ensure(got == want, $"reading BETWEEN 30 AND 10 gave {Py.Repr(got)}, expected {Py.Repr(want)}");
    }
}
