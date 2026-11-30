// Translated from behavioral/dynamodb/check_update_table_gsi_create_zero_write_capacity_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-create-zero-write-capacity-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiCreateZeroWriteCapacityRejected
{
    private const string Check = "update-table-gsi-create-zero-write-capacity-rejected";
    private const string Index = "by-region";

    // The SDK's analyzers refuse a literal 0.
    private static readonly long ZeroUnits = 0;

    private static List<AttributeDefinition> Attrs() =>
        [new("acct", ScalarAttributeType.S), new("region", ScalarAttributeType.S)];

    private static List<GlobalSecondaryIndexUpdate> CreateIndex(long wcu) =>
    [
        new GlobalSecondaryIndexUpdate
        {
            Create = new CreateGlobalSecondaryIndexAction
            {
                IndexName = Index,
                KeySchema = [new("region", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.ALL },
                ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = wcu },
            },
        },
    ];

    /// <summary>Poll until the table itself is ACTIVE; return its description.</summary>
    private static async Task<TableDescription> TableActive(IAmazonDynamoDB ddb, string table, double waitSeconds = 180)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(waitSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            if (desc.TableStatus?.Value == "ACTIVE")
            {
                return desc;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table not ACTIVE after {waitSeconds:0}s: {Py.Repr(desc.TableStatus)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Poll until DescribeTable lists no index; return the description.</summary>
    private static async Task<TableDescription> IndexGone(IAmazonDynamoDB ddb, string table, double waitSeconds = 180)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(waitSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            if (desc.GlobalSecondaryIndexes is not { Count: > 0 })
            {
                return desc;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                var states = desc.GlobalSecondaryIndexes.Select(i => (i.IndexName, i.IndexStatus?.Value)).ToList();
                throw Fail($"index still listed {waitSeconds:0}s after its delete: {Py.Repr(states)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Remove any index still on the table, then the table, waiting until each is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string table)
    {
        TableDescription desc;
        try
        {
            desc = await TableActive(ddb, table);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        foreach (var idx in desc.GlobalSecondaryIndexes ?? [])
        {
            if (idx.IndexStatus?.Value != "DELETING")
            {
                await ddb.UpdateTableAsync(new UpdateTableRequest
                {
                    TableName = table,
                    GlobalSecondaryIndexUpdates = [new GlobalSecondaryIndexUpdate { Delete = new DeleteGlobalSecondaryIndexAction { IndexName = idx.IndexName } }],
                });
            }
        }

        await IndexGone(ddb, table);
        await ddb.DeleteTableAsync(table);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(90);
        while (true)
        {
            try
            {
                await ddb.DescribeTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail("table still present 90s after DeleteTable");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// On a provisioned table, an UpdateTable that creates an index with 0 write capacity units is
    /// refused and adds no index; the same create with 1 unit is accepted and lists the index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-create-zero-write-capacity-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK refuses 0 locally; the service's own answer is what is graded.
        var raw = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsiwcu-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("acct", KeyType.HASH)],
            AttributeDefinitions = Attrs()[..1],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await TableActive(ddb, table);

        var got = await DynamoDbTableChecks.RefusalOf(
            () => raw.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Attrs(), GlobalSecondaryIndexUpdates = CreateIndex(ZeroUnits) }),
            answer => $"the request was accepted but should have been refused: {answer}");
        (string?, string?) expected = (
            "ValidationException",
            "1 validation error detected: Value '0' at "
            + "'globalSecondaryIndexUpdates.1.member.create.provisionedThroughput.writeCapacityUnits' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        var desc = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(desc.TableStatus?.Value == "ACTIVE", $"a refused update left the table {Py.Repr(desc.TableStatus)}");
        Ensure(desc.GlobalSecondaryIndexes is not { Count: > 0 },
            $"a refused create must add no index; found {Py.Repr(desc.GlobalSecondaryIndexes?.Select(i => i.IndexName))}");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Attrs(), GlobalSecondaryIndexUpdates = CreateIndex(1) });
        desc = (await ddb.DescribeTableAsync(table)).Table;
        var listed = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(i => i.IndexName, StringComparer.Ordinal);
        Ensure(listed.Keys.SequenceEqual([Index]), $"the accepted create should list {Py.Repr(Index)}; listed {Py.Repr(DynamoDbItemChecks.Sorted(listed.Keys))}");
        var tp = listed[Index].ProvisionedThroughput;
        Ensure(tp?.ReadCapacityUnits == 1 && tp.WriteCapacityUnits == 1,
            $"index throughput {Py.Repr((tp?.ReadCapacityUnits, tp?.WriteCapacityUnits))}");
        Ensure(Py.Equal(DynamoDbTableChecks.KeySchemaDicts(listed[Index].KeySchema),
                new[] { new Dictionary<string, object?> { ["AttributeName"] = "region", ["KeyType"] = "HASH" } }),
            $"index key schema {Py.Repr(DynamoDbTableChecks.KeySchemaDicts(listed[Index].KeySchema))}");

        // An index that is still building may be deleted; it then leaves the table entirely.
        await TableActive(ddb, table);
        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            GlobalSecondaryIndexUpdates = [new GlobalSecondaryIndexUpdate { Delete = new DeleteGlobalSecondaryIndexAction { IndexName = Index } }],
        });
        desc = await IndexGone(ddb, table);
        Ensure(desc.GlobalSecondaryIndexes is not { Count: > 0 }, $"index still described: {Py.Repr(desc.GlobalSecondaryIndexes?.Select(i => i.IndexName))}");
    }
}
