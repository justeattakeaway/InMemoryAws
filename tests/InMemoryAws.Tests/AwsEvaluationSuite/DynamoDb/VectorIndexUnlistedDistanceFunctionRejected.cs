// Translated from behavioral/dynamodb/check_vector_index_unlisted_distance_function_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vector-index-unlisted-distance-function-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VectorIndexUnlistedDistanceFunctionRejected
{
    private const string Check = "vector-index-unlisted-distance-function-rejected";

    /// <summary>Delete <paramref name="name"/> once it is ACTIVE and wait until it is gone; absent already is fine.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        string? status;
        try
        {
            status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        if (status != "DELETING")
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            await ddb.DeleteTableAsync(name);
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>The check's <c>_create_args</c>, as the JSON boto3 sends (the .NET SDK would re-case "euclidean").</summary>
    private static Dictionary<string, object> CreateArgs(string name, string distance) => new()
    {
        ["TableName"] = name,
        ["KeySchema"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "doc", ["KeyType"] = "HASH" } },
        ["AttributeDefinitions"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "doc", ["AttributeType"] = "S" } },
        ["BillingMode"] = "PAY_PER_REQUEST",
        ["Tags"] = new[] { new Dictionary<string, string> { ["Key"] = "sim2real", ["Value"] = Check } },
        ["VectorIndexes"] = new[]
        {
            new Dictionary<string, object>
            {
                ["IndexName"] = "near",
                ["VectorAttribute"] = new Dictionary<string, string> { ["AttributeName"] = "vec" },
                ["Dimensions"] = 4,
                ["DistanceFunction"] = distance,
                ["Projection"] = new Dictionary<string, string> { ["ProjectionType"] = "KEYS_ONLY" },
            },
        },
    };

    /// <summary>
    /// CreateTable refuses a vector index whose DistanceFunction is not one of COSINE,
    /// DOT_PRODUCT or EUCLIDEAN, matched case-sensitively, and creates no table; the same
    /// request naming EUCLIDEAN creates the table with that distance function.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vector-index-unlisted-distance-function-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var rejected = FidelityContext.UniqueName("sim2real-vdf-bad-");
        var lowered = FidelityContext.UniqueName("sim2real-vdf-low-");
        var accepted = FidelityContext.UniqueName("sim2real-vdf-ok-");

        // Registered before the refused calls: a target that wrongly accepts them still cleans up.
        ctx.OnCleanup(() => DropTable(ddb, rejected));
        var got = await ctx.RawRefusal("CreateTable", CreateArgs(rejected, "MANHATTAN"),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value 'MANHATTAN' at 'vectorIndexes.1.member.distanceFunction'"
            + " failed to satisfy constraint: Member must satisfy enum value set:"
            + " [DOT_PRODUCT, COSINE, EUCLIDEAN]");
        Ensure(got == want, $"an unlisted distance function gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        ctx.OnCleanup(() => DropTable(ddb, lowered));
        got = await ctx.RawRefusal("CreateTable", CreateArgs(lowered, "euclidean"),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        want = (
            "ValidationException",
            "1 validation error detected: Value 'euclidean' at 'vectorIndexes.1.member.distanceFunction'"
            + " failed to satisfy constraint: Member must satisfy enum value set:"
            + " [DOT_PRODUCT, COSINE, EUCLIDEAN]");
        Ensure(got == want, $"a lower-case distance function gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        foreach (var name in new[] { rejected, lowered })
        {
            got = await ddb.DescribeTableRefusal(name);
            want = DynamoDbTableChecks.TableNotFound(name);
            Ensure(got == want, $"after the refused CreateTable, DescribeTable gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = accepted,
            KeySchema = [new("doc", KeyType.HASH)],
            AttributeDefinitions = [new("doc", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = "near",
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                    Dimensions = 4,
                    DistanceFunction = "EUCLIDEAN",
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
        });
        ctx.OnCleanup(() => DropTable(ddb, accepted));
        await ddb.WaitForTableExists(accepted, delaySeconds: 2, maxAttempts: 150);
        var table = (await ddb.DescribeTableAsync(accepted)).Table;
        Ensure(table.TableStatus?.Value == "ACTIVE", $"the control table settled at {Py.Repr(table.TableStatus)}");
        var indexes = table.VectorIndexes;
        Ensure(indexes is { Count: 1 }, $"the control table describes vector indexes {Py.Repr(indexes?.Select(v => v.IndexName).ToList())}, expected exactly one");
        var seen = (indexes![0].IndexName, indexes[0].DistanceFunction?.Value, indexes[0].Dimensions);
        Ensure(seen == ("near", "EUCLIDEAN", 4), $"the control index was described as {Py.Repr(seen)}, expected ('near', 'EUCLIDEAN', 4)");
    }
}
