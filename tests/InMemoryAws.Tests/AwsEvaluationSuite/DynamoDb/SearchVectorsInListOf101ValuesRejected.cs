// Translated from behavioral/dynamodb/check_search_vectors_in_list_of_101_values_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorFilterChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-in-list-of-101-values-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsInListOf101ValuesRejected
{
    private const string Check = "search-vectors-in-list-of-101-values-rejected";
    private const string Index = "tag-vec";
    private const int InLimit = 100;
    private static readonly double[] Probe = [0.6, 0.8];

    /// <summary>
    /// An IN list in a SearchConditionExpression takes up to 100 values: 100 select the item holding
    /// the last one, and 101 fail with ValidationException naming the operand count.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-in-list-of-101-values-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbvec-inlist-");
        await ddb.CreateVectorTable(
            table,
            Check,
            new VectorIndex
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "v" },
                Dimensions = Probe.Length,
                DistanceFunction = VectorDistanceFunction.COSINE,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema = [InlineFilter("tag")],
            },
            ("id", ScalarAttributeType.S),
            ("tag", ScalarAttributeType.S));
        ctx.OnCleanup(DropTableWhenBuilt(ctx, ddb, table, $"table {table} index never finished before delete"));
        await ddb.AwaitBuilt(table, CapSeconds(ctx, 600.0), desc => $"the vector table never became ACTIVE: {desc}");

        var lastTag = $"tag-{InLimit - 1:D3}";
        await ddb.PutItemAsync(table, Item(("id", S("listed")), ("tag", S(lastTag)), ("v", L([.. Floats(Probe)]))));
        await ddb.PutItemAsync(table, Item(("id", S("unlisted")), ("tag", S("tag-other")), ("v", L([.. Floats(Probe)]))));

        var end = FidelityTime.UtcNow + TimeSpan.FromSeconds(CapSeconds(ctx, 120.0));
        while (true)
        {
            var found = (await ddb.SearchedKeys(
                new SearchVectorsRequest { TableName = table, IndexName = Index, TopK = 10, SearchVector = Floats(Probe) },
                "id")).ToHashSet();
            if (found.SetEquals(["listed", "unlisted"]))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < end, $"the unfiltered search never returned both items: {Py.Repr(Sorted(found))}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var selected = Sorted(await ddb.SearchedKeys(InSearch(table, InLimit), "id"));
        Ensure(selected.SequenceEqual(["listed"]), $"an IN list of 100 values selected {Py.Repr(selected)}, not ['listed']");

        var over = (await Refusal(
            () => ddb.SearchVectorsAsync(InSearch(table, InLimit + 1)),
            result => $"expected the call to be refused, but it succeeded: {result}")).CodeAndMessage();
        Ensure(
            over == (
                "ValidationException",
                "Invalid SearchConditionExpression: The IN operator is provided with too many operands; " +
                $"number of operands: {InLimit + 1}"),
            $"an IN list of 101 values answered {Py.Repr(over)}");
    }

    /// <summary>A SearchVectors call whose condition is <c>#t IN</c> a list of <paramref name="count"/> placeholders.</summary>
    private static SearchVectorsRequest InSearch(string table, int count)
    {
        var names = Enumerable.Range(0, count).Select(i => $":t{i}").ToList();
        return new SearchVectorsRequest
        {
            TableName = table,
            IndexName = Index,
            TopK = 10,
            SearchVector = Floats(Probe),
            SearchConditionExpression = $"#t IN ({string.Join(", ", names)})",
            ExpressionAttributeNames = Names(("#t", "tag")),
            ExpressionAttributeValues = Item([.. names.Select((n, i) => (n, S($"tag-{i:D3}")))]),
        };
    }
}
