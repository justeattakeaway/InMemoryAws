// Translated from behavioral/dynamodb/check_create_table_vector_search_schema_unknown_element_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-vector-search-schema-unknown-element-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableVectorSearchSchemaUnknownElementTypeRejected
{
    private const string Check = "create-table-vector-search-schema-unknown-element-type-rejected";

    /// <summary>One vector index over <c>vec</c> whose search schema names <c>colour</c> with <paramref name="elementType"/>.</summary>
    private static CreateTableRequest Spec(string name, string elementType) => new()
    {
        TableName = name,
        KeySchema = [new("id", KeyType.HASH)],
        AttributeDefinitions = [new("id", ScalarAttributeType.S), new("colour", ScalarAttributeType.S)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        VectorIndexes =
        [
            new VectorIndex
            {
                IndexName = "by-vec",
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 3,
                DistanceFunction = "DOT_PRODUCT",
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                SearchSchema = [new SearchSchemaElement { AttributeName = "colour", SearchSchemaElementType = elementType }],
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>Poll DescribeTable until the table and every vector index on it are ACTIVE.</summary>
    private static async Task<TableDescription> UntilReady(IAmazonDynamoDB ddb, string name)
    {
        object? seen = null;
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(300);
        while (FidelityTime.UtcNow < deadline)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var indexes = table.VectorIndexes ?? [];
            List<string?> statuses = [.. indexes.Select(v => v.IndexStatus?.Value)];
            seen = (table.TableStatus?.Value, statuses);
            if (table.TableStatus?.Value == "ACTIVE" && indexes.Count > 0 && statuses.All(s => s == "ACTIVE"))
            {
                return table;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"table or vector index never reached ACTIVE; last seen {Py.Repr(seen)}");
    }

    /// <summary>
    /// CreateTable takes INLINE_FILTER as a vector search schema element type and describes it
    /// back, but refuses an element type outside HASH and INLINE_FILTER and creates no table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-vector-search-schema-unknown-element-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var kept = FidelityContext.UniqueName("sim2real-vecschema-ok-");
        await ddb.CreateTableAsync(Spec(kept, "INLINE_FILTER"));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, kept, waitMaxAttempts: 150));
        var described = (await UntilReady(ddb, kept)).VectorIndexes;
        var schemas = described.Select(v => v.SearchSchema?.Select(e => new Dictionary<string, object?>
        {
            ["AttributeName"] = e.AttributeName,
            ["SearchSchemaElementType"] = e.SearchSchemaElementType?.Value,
        }).ToList()).ToList();
        var wantSchemas = new[] { new[] { new Dictionary<string, object?> { ["AttributeName"] = "colour", ["SearchSchemaElementType"] = "INLINE_FILTER" } } };
        Ensure(Py.Equal(schemas, wantSchemas), $"the vector index search schema was described back as {Py.Repr(schemas)}");

        var refused = FidelityContext.UniqueName("sim2real-vecschema-bad-");
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(Spec(refused, "RANGE")),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        // Registered in case the target accepted the request despite the refusal assertion below.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 150));
        (string?, string?) expected = (
            "ValidationException",
            "1 validation error detected: Value 'RANGE' at "
            + "'vectorIndexes.1.member.searchSchema.1.member.searchSchemaElementType' failed to "
            + "satisfy constraint: Member must satisfy enum value set: [HASH, INLINE_FILTER]");
        Ensure(got == expected, $"element type 'RANGE': expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(refused);
        var gone = DynamoDbTableChecks.TableNotFound(refused);
        Ensure(absent == gone, $"the refused CreateTable left a table behind: expected {Py.Repr(gone)}, got {Py.Repr(absent)}");
    }
}
