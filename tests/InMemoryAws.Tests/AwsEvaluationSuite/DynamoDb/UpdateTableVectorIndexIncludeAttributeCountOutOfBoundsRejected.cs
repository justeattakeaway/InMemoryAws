// Translated from behavioral/dynamodb/check_update_table_vector_index_include_attribute_count_out_of_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-include-attribute-count-out-of-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexIncludeAttributeCountOutOfBoundsRejected
{
    private const string Check = "update-table-vector-index-include-attribute-count-out-of-bounds-rejected";
    private const string Index = "include-ix";
    private const string Path = "vectorIndexUpdates.1.member.create.projection.nonKeyAttributes";

    private static List<VectorIndexUpdate> Include(List<string> names) =>
    [
        new VectorIndexUpdate
        {
            Create = new CreateVectorIndexAction
            {
                IndexName = Index,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "vec" },
                Dimensions = 2,
                DistanceFunction = "COSINE",
                Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = names },
            },
        },
    ];

    /// <summary>
    /// UpdateTable refuses a vector index INCLUDE projection naming 0 or 21 attributes by the model's
    /// list bounds and 20 by the 20-projected-attribute limit, which counts one beyond the names, all
    /// adding no index; one naming 19 is accepted and DescribeTable reports those 19 projected.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-include-attribute-count-out-of-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-vinc-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbVectorIndexChecks.DropTableWhileIndexBusy(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = Item(("id", S("seed")), ("vec", L(N("1"), N("0"))), ("f00", S("x"))),
        });

        List<string> nineteen = [.. Enumerable.Range(0, 19).Select(i => $"f{i:00}")];
        List<string> twenty = [.. nineteen, "f19"];
        List<string> twentyOne = [.. twenty, "f20"];

        var noneNamed = await DynamoDbTableChecks.RefusalOf(
            () => unchecked_.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Include([]) }),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) wantMin = (
            "ValidationException",
            $"1 validation error detected: Value '[]' at '{Path}' failed to satisfy constraint: "
            + "Member must have length greater than or equal to 1");
        Ensure(noneNamed == wantMin, $"an empty NonKeyAttributes: expected {Py.Repr(wantMin)}, got {Py.Repr(noneNamed)}");

        var tooMany = await DynamoDbTableChecks.RefusalOf(
            () => unchecked_.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Include(twentyOne) }),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        var listed = "[" + string.Join(", ", twentyOne) + "]";
        (string?, string?) wantMax = (
            "ValidationException",
            $"1 validation error detected: Value '{listed}' at '{Path}' failed to satisfy constraint: "
            + "Member must have length less than or equal to 20");
        Ensure(tooMany == wantMax, $"21 NonKeyAttributes: expected {Py.Repr(wantMax)}, got {Py.Repr(tooMany)}");

        var atListMax = await DynamoDbTableChecks.RefusalOf(
            () => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Include(twenty) }),
            answer => $"the call was accepted where a refusal was expected: {answer}");
        (string?, string?) wantProjected = (
            "ValidationException",
            "One or more parameter values were invalid: Number of projected attributes for a vector "
            + "index exceeds limit of 20, number of projected attributes:21");
        Ensure(atListMax == wantProjected, $"20 NonKeyAttributes: expected {Py.Repr(wantProjected)}, got {Py.Repr(atListMax)}");

        var afterRefusals = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(afterRefusals.VectorIndexes is not { Count: > 0 },
            $"a refused Create left a vector index behind: {Py.Repr(afterRefusals.VectorIndexes?.Select(v => v.IndexName).ToList())}");

        var accepted = await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Include(nineteen) });
        var echoed = (accepted.TableDescription.VectorIndexes ?? []).Select(v => v.IndexName).ToList();
        Ensure(echoed.SequenceEqual([Index]), $"UpdateTable with 19 NonKeyAttributes described indexes {Py.Repr(echoed)}");

        // An index still in resource allocation refuses its own delete; wait until it has left it.
        var settled = await DynamoDbVectorIndexChecks.Poll(
            () => ddb.VectorIndexNamed(table, Index),
            DynamoDbVectorIndexChecks.LeftResourceAllocation,
            "the INCLUDE vector index never left resource allocation",
            v => Py.Repr(v is null ? null : (v.IndexName, v.IndexStatus?.Value, v.Backfilling)));
        var projection = settled!.Projection;
        Ensure(projection?.ProjectionType?.Value == "INCLUDE", $"stored projection type {Py.Repr(DynamoDbTableChecks.ProjectionDict(projection))}");
        Ensure(DynamoDbItemChecks.Sorted(projection.NonKeyAttributes).SequenceEqual(nineteen),
            $"stored NonKeyAttributes {Py.Repr(projection.NonKeyAttributes)}, expected f00..f18");

        var final = await ddb.DeleteVectorIndexAndAwait(table, Index, "the INCLUDE vector index was not removed");
        Ensure(final.TableStatus?.Value == "ACTIVE", $"table ended {Py.Repr(final.TableStatus)}, expected ACTIVE");
    }
}
