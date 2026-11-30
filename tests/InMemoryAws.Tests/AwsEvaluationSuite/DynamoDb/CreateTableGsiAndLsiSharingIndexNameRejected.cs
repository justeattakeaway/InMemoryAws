// Translated from behavioral/dynamodb/check_create_table_gsi_and_lsi_sharing_index_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-gsi-and-lsi-sharing-index-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableGsiAndLsiSharingIndexNameRejected
{
    private const string Check = "create-table-gsi-and-lsi-sharing-index-name-rejected";

    private static readonly (string Code, string Message) SharedNameCollision = (
        "ValidationException",
        "One or more parameter values were invalid: Duplicate index name: shared-idx");

    private static List<KeySchemaElement> KeySchema => [new("pk", KeyType.HASH), new("sk", KeyType.RANGE)];

    private static List<KeySchemaElement> GsiKeySchema => [new("gsiPk", KeyType.HASH), new("sk", KeyType.RANGE)];

    private static List<KeySchemaElement> LsiKeySchema => [new("pk", KeyType.HASH), new("lsiSk", KeyType.RANGE)];

    private static CreateTableRequest Spec(string table, string gsiName, string lsiName) => new()
    {
        TableName = table,
        KeySchema = KeySchema,
        AttributeDefinitions =
        [
            new("pk", ScalarAttributeType.S),
            new("sk", ScalarAttributeType.S),
            new("gsiPk", ScalarAttributeType.S),
            new("lsiSk", ScalarAttributeType.S),
        ],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        GlobalSecondaryIndexes =
        [
            new GlobalSecondaryIndex
            {
                IndexName = gsiName,
                KeySchema = GsiKeySchema,
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
            },
        ],
        LocalSecondaryIndexes =
        [
            new LocalSecondaryIndex
            {
                IndexName = lsiName,
                KeySchema = LsiKeySchema,
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>Call fn(); assert the error it raises is exactly (code, message).</summary>
    private static async Task ExpectError(Func<Task<CreateTableResponse>> fn, string code, string message)
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            throw Fail($"expected {code}: {Py.Repr(message)}, but the call succeeded: {Py.Repr(result)}");
        }

        Ensure(error.Code == code, $"expected code {Py.Repr(code)}, got {Py.Repr(error.Code)}");
        Ensure(error.Message == message, $"expected message {Py.Repr(message)}, got {Py.Repr(error.Message)}");
    }

    /// <summary>Delete table_name if a wrongly-accepted call created it; tolerate it already being gone.</summary>
    private static Func<Task> DeleteIfPresent(IAmazonDynamoDB ddb, string table) => DynamoDbItemChecks.DropTable(ddb, table);

    /// <summary>
    /// CreateTable refuses a GSI and an LSI declared under the same IndexName; the identical
    /// request with the LSI renamed is created and describes back each index's own key schema
    /// and projection, not merely its name.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-gsi-and-lsi-sharing-index-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var sharedName = "shared-idx";
        var collidingTable = FidelityContext.UniqueName("sim2real-behav-ddb-idxcollide-");
        ctx.OnCleanup(DeleteIfPresent(ddb, collidingTable));
        await ExpectError(() => ddb.CreateTableAsync(Spec(collidingTable, sharedName, sharedName)), SharedNameCollision.Code, SharedNameCollision.Message);
        var got = await ddb.DescribeTableRefusal(collidingTable);
        var expectedMissing = DynamoDbTableChecks.TableNotFound(collidingTable);
        Ensure(got == expectedMissing,
            $"the rejected CreateTable must not create a table: expected {Py.Repr(expectedMissing)}, got {Py.Repr(got)}");

        // Positive control: the identical request, with the LSI alone renamed, is accepted; each
        // index describes back its own key schema and projection, not merely its name.
        var distinctName = "renamed-lsi";
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-idxdistinct-");
        await ddb.CreateTableAsync(Spec(table, sharedName, distinctName));
        ctx.OnCleanup(DeleteIfPresent(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 250);
        var desc = (await ddb.DescribeTableAsync(table)).Table;
        var gsis = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(g => g.IndexName, StringComparer.Ordinal);
        var lsis = (desc.LocalSecondaryIndexes ?? []).ToDictionary(i => i.IndexName, StringComparer.Ordinal);
        Ensure(gsis.Keys.SequenceEqual([sharedName]), $"expected GSIs {{{Py.Repr(sharedName)}}}, got {{{string.Join(", ", gsis.Keys.Select(Py.Repr))}}}");
        var gsiSchema = DynamoDbTableChecks.KeySchemaDicts(gsis[sharedName].KeySchema);
        var wantGsiSchema = DynamoDbTableChecks.KeySchemaDicts(GsiKeySchema);
        Ensure(Py.Equal(gsiSchema, wantGsiSchema),
            $"GSI {Py.Repr(sharedName)} key schema {Py.Repr(gsiSchema)}, expected {Py.Repr(wantGsiSchema)}");
        var gsiProjection = DynamoDbTableChecks.ProjectionDict(gsis[sharedName].Projection);
        Ensure(Py.Equal(gsiProjection, new Dictionary<string, object?> { ["ProjectionType"] = "ALL" }),
            $"GSI {Py.Repr(sharedName)} projection {Py.Repr(gsiProjection)}, expected ALL");
        Ensure(lsis.Keys.SequenceEqual([distinctName]), $"expected LSIs {{{Py.Repr(distinctName)}}}, got {{{string.Join(", ", lsis.Keys.Select(Py.Repr))}}}");
        var lsiSchema = DynamoDbTableChecks.KeySchemaDicts(lsis[distinctName].KeySchema);
        var wantLsiSchema = DynamoDbTableChecks.KeySchemaDicts(LsiKeySchema);
        Ensure(Py.Equal(lsiSchema, wantLsiSchema),
            $"LSI {Py.Repr(distinctName)} key schema {Py.Repr(lsiSchema)}, expected {Py.Repr(wantLsiSchema)}");
        var lsiProjection = DynamoDbTableChecks.ProjectionDict(lsis[distinctName].Projection);
        Ensure(Py.Equal(lsiProjection, new Dictionary<string, object?> { ["ProjectionType"] = "KEYS_ONLY" }),
            $"LSI {Py.Repr(distinctName)} projection {Py.Repr(lsiProjection)}, expected KEYS_ONLY");
    }
}
