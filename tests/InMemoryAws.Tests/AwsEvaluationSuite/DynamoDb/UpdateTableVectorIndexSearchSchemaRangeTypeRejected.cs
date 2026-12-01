// Translated from behavioral/dynamodb/check_update_table_vector_index_search_schema_range_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-search-schema-range-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexSearchSchemaRangeTypeRejected
{
    private const string Check = "update-table-vector-index-search-schema-range-type-rejected";
    private const string Index = "filtered-ix";

    private static UpdateTableRequest WithRole(string table, string role) => new()
    {
        TableName = table,
        AttributeDefinitions = [new("id", ScalarAttributeType.S), new("genre", ScalarAttributeType.S)],
        VectorIndexUpdates =
        [
            new VectorIndexUpdate
            {
                Create = new CreateVectorIndexAction
                {
                    IndexName = Index,
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                    Dimensions = 3,
                    DistanceFunction = "DOT_PRODUCT",
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    SearchSchema = [new SearchSchemaElement { AttributeName = "genre", SearchSchemaElementType = role }],
                },
            },
        ],
    };

    /// <summary>
    /// UpdateTable refuses a vector index SearchSchema element typed RANGE, outside HASH and
    /// INLINE_FILTER, adding no index; the same element typed INLINE_FILTER is accepted and stored.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-search-schema-range-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-vssr-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbVectorIndexChecks.DropTableWhileIndexBusy(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("id", S("seed")), ("genre", S("jazz")), ("vec", L(N("0.5"), N("0.25"), N("1")))),
        });

        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.UpdateTableAsync(WithRole(table, "RANGE")),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value 'RANGE' at "
            + "'vectorIndexUpdates.1.member.create.searchSchema.1.member.searchSchemaElementType' "
            + "failed to satisfy constraint: Member must satisfy enum value set: [HASH, INLINE_FILTER]");
        Ensure(got == want, $"SearchSchemaElementType RANGE: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var afterRefusal = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(afterRefusal.VectorIndexes is not { Count: > 0 },
            $"the refused Create left a vector index behind: {Py.Repr(afterRefusal.VectorIndexes?.Select(v => v.IndexName).ToList())}");

        var accepted = await ddb.UpdateTableAsync(WithRole(table, "INLINE_FILTER"));
        var echoed = (accepted.TableDescription.VectorIndexes ?? []).Select(v => v.IndexName).ToList();
        Ensure(echoed.SequenceEqual([Index]), $"UpdateTable with an INLINE_FILTER element described {Py.Repr(echoed)}");

        // An index still in resource allocation refuses its own delete; wait until it has left it.
        var settled = await DynamoDbVectorIndexChecks.Poll(
            () => ddb.VectorIndexNamed(table, Index),
            DynamoDbVectorIndexChecks.LeftResourceAllocation,
            "the filtered vector index never left resource allocation",
            v => Py.Repr(v is null ? null : (v.IndexName, v.IndexStatus?.Value, v.Backfilling)));
        var stored = (settled!.SearchSchema ?? []).Select(e => new Dictionary<string, object?>
        {
            ["AttributeName"] = e.AttributeName,
            ["SearchSchemaElementType"] = e.SearchSchemaElementType?.Value,
        }).ToList();
        Ensure(Py.Equal(stored, new[] { new Dictionary<string, object?> { ["AttributeName"] = "genre", ["SearchSchemaElementType"] = "INLINE_FILTER" } }),
            $"DescribeTable stored SearchSchema {Py.Repr(stored)}");

        var final = await ddb.DeleteVectorIndexAndAwait(table, Index, "the filtered vector index was not removed");
        Ensure(final.TableStatus?.Value == "ACTIVE", $"table ended {Py.Repr(final.TableStatus)}, expected ACTIVE");
    }
}
