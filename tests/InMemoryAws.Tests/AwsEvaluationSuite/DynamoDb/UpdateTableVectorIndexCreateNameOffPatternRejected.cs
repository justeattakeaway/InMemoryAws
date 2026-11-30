// Translated from behavioral/dynamodb/check_update_table_vector_index_create_name_off_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-vector-index-create-name-off-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableVectorIndexCreateNameOffPatternRejected
{
    private const string Check = "update-table-vector-index-create-name-off-pattern-rejected";

    private static List<VectorIndexUpdate> Create(string name) =>
    [
        new VectorIndexUpdate
        {
            Create = new CreateVectorIndexAction
            {
                IndexName = name,
                VectorAttribute = new VectorAttributeDefinition { AttributeName = "embedding" },
                Dimensions = 4,
                DistanceFunction = "COSINE",
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
            },
        },
    ];

    private static async Task<List<string>> VectorIndexes(IAmazonDynamoDB ddb, string table) =>
        [.. ((await ddb.DescribeTableAsync(table)).Table.VectorIndexes ?? []).Select(v => v.IndexName)];

    /// <summary>
    /// A vector index Create whose IndexName holds a character outside [a-zA-Z0-9_.-] is refused
    /// on the name pattern, ahead of the table's billing mode; a well-formed name reaches that rule.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-vector-index-create-name-off-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-vecname-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("id", ScalarAttributeType.S)],
            KeySchema = [new("id", KeyType.HASH)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        const string bad = "emb/idx";
        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Create(bad) }),
            answer => $"the call was expected to be refused but succeeded: {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{bad}' at "
            + "'vectorIndexUpdates.1.member.create.indexName' failed to satisfy constraint: "
            + "Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+");
        Ensure(got == want, $"IndexName {Py.Repr(bad)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var after = await VectorIndexes(ddb, table);
        Ensure(after.Count == 0, $"the refused Create left a vector index: {Py.Repr(after)}");

        const string good = "emb_idx.v1";
        got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, VectorIndexUpdates = Create(good) }),
            answer => $"the call was expected to be refused but succeeded: {answer}");
        want = (
            "ValidationException",
            "One or more parameter values were invalid: Vector indexes are only supported for "
            + "PAY_PER_REQUEST tables");
        Ensure(got == want, $"well-formed IndexName {Py.Repr(good)}: expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var final = (await ddb.DescribeTableAsync(table)).Table;
        var summary = (final.TableStatus?.Value, final.BillingModeSummary?.BillingMode?.Value ?? "PROVISIONED", (final.VectorIndexes ?? []).Count);
        Ensure(summary == ("ACTIVE", "PROVISIONED", 0), $"the refused Creates changed the table: {Py.Repr(summary)}");
    }
}
