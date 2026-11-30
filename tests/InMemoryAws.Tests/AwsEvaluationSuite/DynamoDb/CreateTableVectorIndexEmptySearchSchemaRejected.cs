// Translated from behavioral/dynamodb/check_create_table_vector_index_empty_search_schema_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-vector-index-empty-search-schema-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableVectorIndexEmptySearchSchemaRejected
{
    private const string Check = "create-table-vector-index-empty-search-schema-rejected";
    private const double IndexActiveDeadlineSeconds = 600.0;
    private const double SearchVisibleDeadlineSeconds = 180.0;

    private static AttributeValue Vector(params string[] values) => L([.. values.Select(N)]);

    /// <summary>
    /// CreateTable with a vector index whose SearchSchema is an empty list is refused and creates no
    /// table; one HASH element is accepted, and a search scoped to that partition finds its item.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-vector-index-empty-search-schema-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var raw = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-vss-");

        Task<CreateTableResponse> Create(List<SearchSchemaElement> searchSchema) => raw.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("docId", ScalarAttributeType.S), new("tenant", ScalarAttributeType.S)],
            KeySchema = [new("docId", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = "by-embedding",
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                    SearchSchema = searchSchema,
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    Dimensions = 3,
                    DistanceFunction = "EUCLIDEAN",
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        var got = await DynamoDbTableChecks.RefusalOf(() => Create([]),
            answer => $"the call was expected to be refused but returned {answer}");
        var expected =
            "1 validation error detected: Value '[]' at 'vectorIndexes.1.member.searchSchema' failed "
            + "to satisfy constraint: Member must have length greater than or equal to 1";
        Ensure(got == ("ValidationException", expected),
            $"an empty SearchSchema gave {Py.Repr(got)}, expected {Py.Repr(("ValidationException", expected))}");
        got = await ddb.DescribeTableRefusal(table);
        var absent = $"Requested resource not found: Table: {table} not found";
        Ensure(got == ("ResourceNotFoundException", absent),
            $"after the refused create DescribeTable gave {Py.Repr(got)}, expected {Py.Repr(("ResourceNotFoundException", absent))}");

        await Create([new SearchSchemaElement { AttributeName = "tenant", SearchSchemaElementType = "HASH" }]);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexActiveDeadlineSeconds);
        (string?, List<string?>)? state = null;
        List<VectorIndexDescription> indexes = [];
        var pause = 1.0;
        while (FidelityTime.UtcNow < deadline)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            indexes = desc.VectorIndexes ?? [];
            state = (desc.TableStatus?.Value, [.. indexes.Select(v => v.IndexStatus?.Value)]);
            if (state.Value.Item1 == "ACTIVE" && state.Value.Item2.SequenceEqual(["ACTIVE"]))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(30.0, pause * 2);
        }

        Ensure(state is { Item1: "ACTIVE" } s && s.Item2.SequenceEqual(["ACTIVE"]),
            $"table and vector index status were {Py.Repr(state)} after {IndexActiveDeadlineSeconds:0.0}s");
        var schema = indexes[0].SearchSchema?.Select(e => new Dictionary<string, object?>
        {
            ["AttributeName"] = e.AttributeName,
            ["SearchSchemaElementType"] = e.SearchSchemaElementType?.Value,
        }).ToList();
        Ensure(Py.Equal(schema, new[] { new Dictionary<string, object?> { ["AttributeName"] = "tenant", ["SearchSchemaElementType"] = "HASH" } }),
            $"DescribeTable reports SearchSchema {Py.Repr(schema)}");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("docId", S("doc-a")), ("tenant", S("north")), ("embedding", Vector("1.0", "0.0", "0.0"))),
        });
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("docId", S("doc-b")), ("tenant", S("south")), ("embedding", Vector("1.0", "0.0", "0.0"))),
        });
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SearchVisibleDeadlineSeconds);
        List<string> found = [];
        while (FidelityTime.UtcNow < deadline)
        {
            var results = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = table,
                IndexName = "by-embedding",
                SearchVector = [N("1.0"), N("0.0"), N("0.0")],
                SearchConditionExpression = "#t = :t",
                ExpressionAttributeNames = Names(("#t", "tenant")),
                ExpressionAttributeValues = Item((":t", S("north"))),
                TopK = 5,
            })).SearchResults ?? [];
            found = DynamoDbItemChecks.Sorted(results.Select(r => r.Item["docId"].S));
            if (found.Count > 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(found.SequenceEqual(["doc-a"]),
            $"a search scoped to tenant 'north' returned documents {Py.Repr(found)}, expected only doc-a");
    }
}
