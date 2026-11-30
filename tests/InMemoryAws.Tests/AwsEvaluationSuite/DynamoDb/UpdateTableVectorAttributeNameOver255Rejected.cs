// Translated from behavioral/dynamodb/check_update_table_vector_attribute_name_over_255_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-attribute-name-over-255-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorAttributeNameOver255Rejected
{
    private const string Check = "update-table-vector-attribute-name-over-255-rejected";
    private const double IndexActiveDeadlineSeconds = 1500.0;
    private const double SearchVisibleDeadlineSeconds = 180.0;
    private const double TableGoneWaitSeconds = 300.0;
    private const double TeardownRetryDeadlineSeconds = 420.0;

    /// <summary>Delete the table once no index is still being built, then wait until it is gone.</summary>
    internal static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(TeardownRetryDeadlineSeconds);
        for (var attempt = 0; ; attempt++)
        {
            Ensure(attempt < 10, "DeleteTable was still refused as in use after 10 attempts");
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
            if (error is null)
            {
                break;
            }

            if (error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || FidelityTime.UtcNow > deadline)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, attempt))));
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: (int)(TableGoneWaitSeconds / 2));
    }

    private static Task<UpdateTableResponse> AddIndex(IAmazonDynamoDB ddb, string table, string attribute) =>
        ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            VectorIndexUpdates =
            [
                new VectorIndexUpdate
                {
                    Create = new CreateVectorIndexAction
                    {
                        IndexName = "near-points",
                        VectorAttribute = new VectorAttributeDefinition { AttributeName = attribute },
                        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                        Dimensions = 2,
                        DistanceFunction = "DOT_PRODUCT",
                    },
                },
            ],
        });

    /// <summary>
    /// UpdateTable adding a vector index whose vector attribute name has 256 characters is refused
    /// and adds no index; a 255-character name is accepted, and vectors stored under it are searchable.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-attribute-name-over-255-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-vattr-");
        await ddb.CreateKeyedTable(table, "pointId", Check);
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var longest = new string('v', 254) + "x";
        var tooLong = longest + "y";
        var got = await DynamoDbTableChecks.RefusalOf(() => AddIndex(ddb, table, tooLong),
            answer => $"the call was expected to be refused but returned {answer}");
        var expected =
            $"1 validation error detected: Value '{tooLong}' at "
            + "'vectorIndexUpdates.1.member.create.vectorAttribute.attributeName' failed to satisfy "
            + "constraint: Member must have length less than or equal to 255";
        Ensure(got == ("ValidationException", expected),
            $"a 256-character vector attribute name gave {Py.Repr(got)}, expected "
            + $"{Py.Repr(("ValidationException", expected))}");
        var unchanged = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(unchanged.VectorIndexes is not { Count: > 0 } && unchanged.TableStatus?.Value == "ACTIVE",
            $"after the refused update the table is {Py.Repr(unchanged.TableStatus)} with vector indexes "
            + $"{Py.Repr((unchanged.VectorIndexes ?? []).Select(v => v.IndexName).ToList())}");

        await AddIndex(ddb, table, longest);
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
        var stored = indexes[0].VectorAttribute.AttributeName;
        Ensure(stored == longest,
            $"DescribeTable reports a vector attribute name of {stored.Length} characters, "
            + "expected the 255-character name");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("pointId", S("p-east")), (longest, L(N("1.0"), N("0.0")))),
        });
        deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(SearchVisibleDeadlineSeconds);
        List<string> found = [];
        while (FidelityTime.UtcNow < deadline)
        {
            var results = (await ddb.SearchVectorsAsync(new SearchVectorsRequest
            {
                TableName = table,
                IndexName = "near-points",
                SearchVector = [N("1.0"), N("0.0")],
                TopK = 3,
            })).SearchResults ?? [];
            found = [.. results.Select(r => r.Item["pointId"].S)];
            if (found.Count > 0)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(found.SequenceEqual(["p-east"]), $"searching the index returned points {Py.Repr(found)}, expected p-east");
    }
}
