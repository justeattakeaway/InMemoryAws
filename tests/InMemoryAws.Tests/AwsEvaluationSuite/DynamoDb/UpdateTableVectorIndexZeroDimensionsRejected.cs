// Translated from behavioral/dynamodb/check_update_table_vector_index_zero_dimensions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-zero-dimensions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexZeroDimensionsRejected
{
    private const string Check = "update-table-vector-index-zero-dimensions-rejected";
    private const string Index = "embedding-ix";

    // The SDK's analyzers refuse a literal 0.
    private static readonly int ZeroDimensions = 0;

    private static VectorIndexUpdate CreateAction(int dimensions) => new()
    {
        Create = new CreateVectorIndexAction
        {
            IndexName = Index,
            VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
            Dimensions = dimensions,
            DistanceFunction = "EUCLIDEAN",
            Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
        },
    };

    /// <summary>
    /// UpdateTable refuses a vector index Create with Dimensions 0 by the model's range rule and adds
    /// nothing, while the same Create with Dimensions 1 is accepted and stored as one dimension.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-zero-dimensions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-vdim0-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbVectorIndexChecks.DropTableWhileIndexBusy(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        for (var n = 0; n < 3; n++)
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = Item(("id", S($"row-{n}")), ("vec", L(N($"{n + 1}")))),
            });
        }

        var got = await DynamoDbTableChecks.RefusalOf(
            () => unchecked_.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = [CreateAction(ZeroDimensions)] }),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value '0' at 'vectorIndexUpdates.1.member.create.dimensions' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"Dimensions 0 on UpdateTable: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var afterRefusal = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(afterRefusal.VectorIndexes is not { Count: > 0 },
            $"the refused Create left a vector index behind: {Py.Repr(afterRefusal.VectorIndexes?.Select(v => v.IndexName).ToList())}");
        Ensure(afterRefusal.TableStatus?.Value == "ACTIVE",
            $"the refused Create moved the table out of ACTIVE: {Py.Repr(afterRefusal.TableStatus)}");

        var accepted = await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = [CreateAction(1)] });
        var echoed = (accepted.TableDescription.VectorIndexes ?? []).Select(v => (v.IndexName, v.Dimensions)).ToList();
        Ensure(echoed.SequenceEqual([(Index, (int?)1)]), $"UpdateTable with Dimensions 1 described {Py.Repr(echoed)}");

        // An index still in resource allocation refuses its own delete; wait until it has left it.
        var settled = await DynamoDbVectorIndexChecks.Poll(
            () => ddb.VectorIndexNamed(table, Index),
            DynamoDbVectorIndexChecks.LeftResourceAllocation,
            "the one-dimension vector index never left resource allocation",
            v => Py.Repr(v is null ? null : (v.IndexName, v.IndexStatus?.Value, v.Backfilling)));
        Ensure(settled!.Dimensions == 1, $"DescribeTable stored Dimensions {Py.Repr(settled.Dimensions)}, not 1");
        Ensure(settled.VectorAttribute?.AttributeName == "vec",
            $"DescribeTable stored VectorAttribute {Py.Repr(new Dictionary<string, object?> { ["AttributeName"] = settled.VectorAttribute?.AttributeName })}");

        var final = await ddb.DeleteVectorIndexAndAwait(table, Index, "the one-dimension vector index was not removed");
        var count = (await ddb.ScanAsync(new ScanRequest { TableName = table, Select = Select.COUNT, ConsistentRead = true })).Count;
        Ensure(count == 3, $"the table holds {count} items after the index lifecycle, expected 3 ({Py.Repr(final.TableStatus)})");
    }
}
