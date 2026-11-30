// Translated from behavioral/dynamodb/check_search_vectors_map_element_rejected_as_non_number_at_any_key_length.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.search-vectors-map-element-rejected-as-non-number-at-any-key-length</summary>
[Category("AwsEvaluationSuite")]
public sealed class SearchVectorsMapElementRejectedAsNonNumberAtAnyKeyLength
{
    private const string Check = "search-vectors-map-element-rejected-as-non-number-at-any-key-length";

    private static readonly (string?, string?) NotAFloat = (
        "ValidationException",
        "Search vector contains invalid values. All values in the search vector must be a "
        + "32-bit floating-point number attribute");

    private static List<AttributeValue> Numbers(params int[] values) =>
        [.. values.Select(v => N(v.ToString(System.Globalization.CultureInfo.InvariantCulture)))];

    private static Task<(string? Code, string? Message)> Refusal(Func<Task<SearchVectorsResponse>> call) =>
        DynamoDbTableChecks.RefusalOf(call, answer => $"SearchVectors was expected to be refused but returned {answer}");

    /// <summary>Poll until the table and every vector index on it report ACTIVE.</summary>
    private static async Task IndexReady(IAmazonDynamoDB ddb, string table, double budgetSeconds = 450)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        (string?, List<string?>)? states = null;
        while (FidelityTime.UtcNow < deadline)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            states = (desc.TableStatus?.Value, [.. (desc.VectorIndexes ?? []).Select(v => v.IndexStatus?.Value)]);
            if (states.Value.Item1 == "ACTIVE" && states.Value.Item2.Count > 0 && states.Value.Item2.All(s => s == "ACTIVE"))
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }

        throw Fail($"table and vector index never both ACTIVE; last {Py.Repr(states)}");
    }

    /// <summary>The pk of the single nearest item, polled until the index has indexed it.</summary>
    private static async Task<List<string>> Nearest(IAmazonDynamoDB ddb, string table, double budgetSeconds = 120)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (FidelityTime.UtcNow < deadline)
        {
            var hits = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = table,
                IndexName = "by-emb",
                TopK = 1,
                SearchVector = Numbers(0, 1, 0),
            })).SearchResults ?? [];
            if (hits.Count > 0)
            {
                return [.. hits.Select(h => h.Item["pk"].S)];
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"the index returned no result within {budgetSeconds:0}s");
    }

    /// <summary>
    /// SearchVectors refuses a map element in SearchVector as a non-number whether its key is
    /// empty or 65536 characters long; a numeric search on the same index answers before and after.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.search-vectors-map-element-rejected-as-non-number-at-any-key-length")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-vecmap-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("pk", KeyType.HASH)],
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = "by-emb",
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
                    Dimensions = 3,
                    DistanceFunction = "EUCLIDEAN",
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        await IndexReady(ddb, table);

        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("pk", S("north")), ("emb", new AttributeValue { L = Numbers(0, 1, 0) })) });
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("pk", S("east")), ("emb", new AttributeValue { L = Numbers(1, 0, 0) })) });
        Ensure((await Nearest(ddb, table)).SequenceEqual(["north"]), "the control search did not rank 'north' first");

        List<AttributeValue> emptyKey = [M((string.Empty, N("1"))), .. Numbers(1, 0)];
        var got = await Refusal(() => ddb.SearchVectorsAsync(new SearchVectorsRequest
        {
            TableName = table,
            IndexName = "by-emb",
            TopK = 1,
            SearchVector = emptyKey,
        }));
        Ensure(got == NotAFloat, $"a map element with an empty key answered {Py.Repr(got)}");

        List<AttributeValue> longKey = [M((new string('k', 65536), N("1"))), .. Numbers(1, 0)];
        got = await Refusal(() => ddb.SearchVectorsAsync(new SearchVectorsRequest
        {
            TableName = table,
            IndexName = "by-emb",
            TopK = 1,
            SearchVector = longKey,
        }));
        Ensure(got == NotAFloat, $"a map element with a 65536-character key answered {Py.Repr(got)}");

        Ensure((await Nearest(ddb, table)).SequenceEqual(["north"]), "after the refusals the search no longer ranks 'north'");
    }
}
