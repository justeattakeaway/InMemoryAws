// Translated from behavioral/dynamodb/check_update_table_vector_index_unknown_distance_function_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-unknown-distance-function-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexUnknownDistanceFunctionRejected
{
    private const string Check = "update-table-vector-index-unknown-distance-function-rejected";
    private const double IndexWaitSeconds = 240;

    /// <summary>Delete the table once it is settled and wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
            await ddb.DeleteTableAsync(name);
            await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    private static Dictionary<string, object> VectorIndexJson(string name, string metric) => new()
    {
        ["IndexName"] = name,
        ["VectorAttribute"] = new Dictionary<string, string> { ["AttributeName"] = "embedding" },
        ["Dimensions"] = 4,
        ["DistanceFunction"] = metric,
        ["Projection"] = new Dictionary<string, string> { ["ProjectionType"] = "KEYS_ONLY" },
    };

    private static string Describe(List<VectorIndexDescription>? indexes) =>
        Py.Repr((indexes ?? []).Select(v => (v.IndexName, v.IndexStatus?.Value, v.DistanceFunction?.Value, v.Dimensions, v.VectorAttribute?.AttributeName)).ToList());

    /// <summary>
    /// UpdateTable refuses a vector index whose DistanceFunction is outside COSINE, DOT_PRODUCT and
    /// EUCLIDEAN, case included, and adds no index; the table keeps its EUCLIDEAN index unchanged.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-unknown-distance-function-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-vecdist-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = "nearest",
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                    Dimensions = 4,
                    DistanceFunction = "EUCLIDEAN",
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        // Positive control: an allowed DistanceFunction is accepted and reported back.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexWaitSeconds);
        var indexes = (await ddb.DescribeTableAsync(table)).Table.VectorIndexes ?? [];
        Ensure(indexes.Select(v => v.IndexName).SequenceEqual(["nearest"]), $"the table reports vector indexes {Describe(indexes)}");
        while (indexes[0].IndexStatus?.Value != "ACTIVE")
        {
            Ensure(FidelityTime.UtcNow < deadline, $"the vector index stayed {Py.Repr(indexes[0].IndexStatus)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
            indexes = (await ddb.DescribeTableAsync(table)).Table.VectorIndexes;
        }

        Ensure(indexes[0].DistanceFunction?.Value == "EUCLIDEAN", $"the index reports DistanceFunction {Py.Repr(indexes[0].DistanceFunction)}");
        var before = Describe(indexes);
        foreach (var metric in new[] { "MANHATTAN", "euclidean" })
        {
            // Sent as JSON: the .NET SDK would send "euclidean" as its constant EUCLIDEAN.
            var got = await ctx.RawRefusal("UpdateTable", new Dictionary<string, object>
            {
                ["TableName"] = table,
                ["VectorIndexUpdates"] = new[] { new Dictionary<string, object> { ["Create"] = VectorIndexJson("second", metric) } },
            }, answer => $"the call was accepted but should have been refused: {answer}");
            Ensure(got == (
                "ValidationException",
                $"1 validation error detected: Value '{metric}' at "
                + "'vectorIndexUpdates.1.member.create.distanceFunction' failed to satisfy constraint: "
                + "Member must satisfy enum value set: [DOT_PRODUCT, COSINE, EUCLIDEAN]"),
                $"DistanceFunction {Py.Repr(metric)} answered {Py.Repr(got)}");
        }

        var after = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(after.TableStatus?.Value == "ACTIVE", $"the refused updates left the table {Py.Repr(after.TableStatus)}");
        Ensure(Describe(after.VectorIndexes) == before,
            $"the refused updates changed the vector indexes from {before} to {Describe(after.VectorIndexes)}");
    }
}
