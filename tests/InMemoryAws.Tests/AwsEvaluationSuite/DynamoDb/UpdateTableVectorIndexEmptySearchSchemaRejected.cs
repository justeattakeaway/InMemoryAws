// Translated from behavioral/dynamodb/check_update_table_vector_index_empty_search_schema_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-empty-search-schema-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexEmptySearchSchemaRejected
{
    private const string Check = "update-table-vector-index-empty-search-schema-rejected";
    private const double IndexActiveTimeoutSeconds = 1200;
    private const double SettleTimeoutSeconds = 900;

    /// <summary>Delete the table once no vector index is still being built, then wait until it is gone.</summary>
    private static async Task DropWhenIdle(IAmazonDynamoDB ddb, string name, double timeoutSeconds = SettleTimeoutSeconds)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(timeoutSeconds);
        var pause = 1.0;
        while (true)
        {
            TableDescription tbl;
            try
            {
                tbl = (await ddb.DescribeTableAsync(name)).Table;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            var busy = (tbl.VectorIndexes ?? []).Where(v => v.IndexStatus?.Value != "ACTIVE").Select(v => v.IndexName).ToList();
            if (tbl.TableStatus?.Value == "ACTIVE" && busy.Count == 0)
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{name} still building {Py.Repr(busy)} after {timeoutSeconds:0}s; not deleted");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 20.0);
        }

        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    private static VectorIndexUpdate CreateAction(List<SearchSchemaElement> searchSchema) => new()
    {
        Create = new CreateVectorIndexAction
        {
            IndexName = "tenant-emb",
            VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
            Dimensions = 3,
            DistanceFunction = "EUCLIDEAN",
            Projection = new Projection { ProjectionType = ProjectionType.ALL },
            SearchSchema = searchSchema,
        },
    };

    private static List<AttributeDefinition> Definitions() =>
        [new("docId", ScalarAttributeType.S), new("tenant", ScalarAttributeType.S)];

    /// <summary>
    /// UpdateTable refuses a vector index whose SearchSchema is an empty list and adds none, and the
    /// same index with one HASH element is accepted and reaches ACTIVE with that schema.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-empty-search-schema-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // The SDK checks list lengths itself; switch that off so the service judges the empty list.
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-vecss-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("docId", ScalarAttributeType.S)],
            KeySchema = [new("docId", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropWhenIdle(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Definitions(), VectorIndexUpdates = [CreateAction([])] }),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '[]' at "
            + "'vectorIndexUpdates.1.member.create.searchSchema' failed to satisfy constraint: "
            + "Member must have length greater than or equal to 1"),
            $"an empty SearchSchema answered {Py.Repr(got)}");
        var after = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(after.VectorIndexes is not { Count: > 0 },
            $"the refused update still added {Py.Repr(after.VectorIndexes?.Select(v => v.IndexName).ToList())}");

        List<SearchSchemaElement> One() => [new SearchSchemaElement { AttributeName = "tenant", SearchSchemaElementType = "HASH" }];
        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Definitions(), VectorIndexUpdates = [CreateAction(One())] });
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexActiveTimeoutSeconds);
        // The index builds in the background; the poll interval grows so a slow build costs few reads.
        var pause = 1.0;
        VectorIndexDescription index;
        while (true)
        {
            var tbl = (await ddb.DescribeTableAsync(table)).Table;
            var found = (tbl.VectorIndexes ?? []).Where(v => v.IndexName == "tenant-emb").ToList();
            Ensure(found.Count > 0, $"the accepted vector index is not listed: {Py.Repr(tbl.VectorIndexes?.Select(v => v.IndexName).ToList())}");
            if (found[0].IndexStatus?.Value == "ACTIVE" && tbl.TableStatus?.Value == "ACTIVE")
            {
                index = found[0];
                break;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"the vector index stayed {Py.Repr(found[0].IndexStatus)} for {IndexActiveTimeoutSeconds:0}s");
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 20.0);
        }

        var schema = (index.SearchSchema ?? []).Select(e => new Dictionary<string, object?>
        {
            ["AttributeName"] = e.AttributeName,
            ["SearchSchemaElementType"] = e.SearchSchemaElementType?.Value,
        }).ToList();
        var shape = (schema, new Dictionary<string, object?> { ["AttributeName"] = index.VectorAttribute?.AttributeName }, index.Dimensions, index.DistanceFunction?.Value);
        var wantShape = (
            new List<Dictionary<string, object?>> { new() { ["AttributeName"] = "tenant", ["SearchSchemaElementType"] = "HASH" } },
            new Dictionary<string, object?> { ["AttributeName"] = "emb" },
            (int?)3,
            "EUCLIDEAN");
        Ensure(Py.Equal(shape, wantShape), $"the ACTIVE vector index describes as {Py.Repr(shape)}");
    }
}
