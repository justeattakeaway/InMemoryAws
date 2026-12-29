// Translated from behavioral/dynamodb/check_vector_index_inline_filter_limit_eighteen_served_nineteen_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbVectorWriteChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vector-index-inline-filter-limit-eighteen-served-nineteen-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VectorIndexInlineFilterLimitEighteenServedNineteenRejected
{
    private const string Check = "vector-index-inline-filter-limit-eighteen-served-nineteen-rejected";
    private const int FilterLimit = 18;
    private const int Dims = 4;

    /// <summary>
    /// A vector index takes at most 18 INLINE_FILTER elements: 18 are accepted and the last one
    /// filters SearchVectors results, while 19 fail CreateTable with ValidationException.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vector-index-inline-filter-limit-eighteen-served-nineteen-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var served = FidelityContext.UniqueName("sim2real-ddbvec-flt18-");
        var refused = FidelityContext.UniqueName("sim2real-ddbvec-flt19-");
        var atLimit = FilterNames(FilterLimit);
        var overLimit = FilterNames(FilterLimit + 1);

        await ddb.CreateTableAsync(CreateRequest(served, atLimit));
        ctx.OnCleanup(DropSettledTable(ctx, ddb, served));

        // Registered before the call so a target that wrongly creates the table still removes it.
        ctx.OnCleanup(DropSettledTable(ctx, ddb, refused));
        var got = await RefusedWith(
            () => ddb.CreateTableAsync(CreateRequest(refused, overLimit)),
            answer => $"expected the call to be refused, but it succeeded: {answer}");
        Ensure(
            got == (
                "ValidationException",
                $"One or more parameter values were invalid: Value '{FilterLimit + 1}' at 'SearchSchema' " +
                "failed to satisfy constraint: Member must have INLINE_FILTER count less than or " +
                $"equal to {FilterLimit}"),
            $"19 INLINE_FILTER elements answered {Py.Repr(got)}");

        var end = Deadline(ctx, 600.0);
        var table = (await ddb.DescribeTableAsync(served)).Table;
        while (!IsSettled(table))
        {
            Ensure(FidelityTime.UtcNow < end, $"the 18-filter table never became ACTIVE: {Statuses(table)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            table = (await ddb.DescribeTableAsync(served)).Table;
        }

        var schema = (table.VectorIndexes[0].SearchSchema ?? []).Select(e => e.AttributeName).ToList();
        Ensure(schema.SequenceEqual(atLimit), $"the 18-filter SearchSchema was described back as {Py.Repr(schema)}");

        var gone = await RefusedWith(
            () => ddb.DescribeTableAsync(refused),
            answer => $"expected the call to be refused, but it succeeded: {answer}");
        Ensure(
            gone == ("ResourceNotFoundException", $"Requested resource not found: Table: {refused} not found"),
            $"the refused table answered DescribeTable with {Py.Repr(gone)}");

        await ddb.PutItemAsync(served, FilteredItem("kept", atLimit, "match"));
        await ddb.PutItemAsync(served, FilteredItem("dropped", atLimit, "other"));

        // The index is populated asynchronously; poll until both items are searchable.
        end = Deadline(ctx, 120.0);
        while (true)
        {
            var unfiltered = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = served,
                IndexName = "emb-idx",
                TopK = 10,
                SearchVector = Probe(),
            })).SearchResults ?? [];
            var seen = Sorted(unfiltered.Select(r => r.Item["pk"].S));
            if (seen.SequenceEqual(["dropped", "kept"]))
            {
                break;
            }

            Ensure(FidelityTime.UtcNow < end, $"unfiltered search never returned both items: {Py.Repr(seen)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var filtered = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
        {
            TableName = served,
            IndexName = "emb-idx",
            TopK = 10,
            SearchVector = Probe(),
            SearchConditionExpression = "#last = :v",
            ExpressionAttributeNames = Names(("#last", atLimit[^1])),
            ExpressionAttributeValues = Item((":v", S("match"))),
        })).SearchResults ?? [];
        var hits = Sorted(filtered.Select(r => r.Item["pk"].S));
        Ensure(hits.SequenceEqual(["kept"]), $"filtering on the 18th INLINE_FILTER returned {Py.Repr(hits)}, not ['kept']");
    }

    private static List<AttributeValue> Probe() => [N("0.5"), N("0.5"), N("0.5"), N("0.5")];

    private static List<string> FilterNames(int count) => [.. Enumerable.Range(0, count).Select(i => $"flt{i:00}")];

    /// <summary>A one-index on-demand CreateTable whose SearchSchema lists <paramref name="filters"/> as INLINE_FILTER.</summary>
    private static CreateTableRequest CreateRequest(string table, List<string> filters) => new()
    {
        TableName = table,
        KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
        AttributeDefinitions =
        [
            new AttributeDefinition("pk", ScalarAttributeType.S),
            .. filters.Select(f => new AttributeDefinition(f, ScalarAttributeType.S)),
        ],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        VectorIndexes =
        [
            new VectorIndex
            {
                IndexName = "emb-idx",
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
                Dimensions = Dims,
                DistanceFunction = "EUCLIDEAN",
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                SearchSchema =
                [
                    .. filters.Select(f => new SearchSchemaElement { AttributeName = f, SearchSchemaElementType = "INLINE_FILTER" }),
                ],
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    private static DateTimeOffset Deadline(FidelityContext ctx, double capSeconds) =>
        FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 60.0)));

    /// <summary>Delete <paramref name="name"/> once no index is still building, then wait until it is gone.</summary>
    private static Func<Task> DropSettledTable(FidelityContext ctx, IAmazonDynamoDB ddb, string name) => async () =>
    {
        var end = Deadline(ctx, 300.0);
        while (true)
        {
            TableDescription table;
            try
            {
                table = (await ddb.DescribeTableAsync(name)).Table;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (IsSettled(table) || table.VectorIndexes is null or { Count: 0 })
            {
                break;
            }

            if (FidelityTime.UtcNow > end)
            {
                throw Fail($"table {name} never settled before delete: {Statuses(table)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        await DropTable(ddb, name, waitMaxAttempts: 150)();
    };

    private static Dictionary<string, AttributeValue> FilteredItem(string pk, List<string> filters, string lastValue)
    {
        var item = Item(("pk", S(pk)), ("emb", new AttributeValue { L = Probe() }));
        foreach (var f in filters[..^1])
        {
            item[f] = S("same");
        }

        item[filters[^1]] = S(lastValue);
        return item;
    }
}
