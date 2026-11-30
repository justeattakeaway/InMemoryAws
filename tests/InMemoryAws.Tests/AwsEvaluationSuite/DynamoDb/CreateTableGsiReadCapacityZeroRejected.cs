// Translated from behavioral/dynamodb/check_create_table_gsi_read_capacity_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-gsi-read-capacity-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableGsiReadCapacityZeroRejected
{
    private const string Check = "create-table-gsi-read-capacity-zero-rejected";

    // From a field: the SDK's analyzers refuse a literal value below the modelled minimum.
    private static readonly long ZeroUnits = 0;

    /// <summary>A provisioned 2/2 table whose one GSI asks for <paramref name="indexRcu"/> reads and 1 write.</summary>
    private static CreateTableRequest TableSpec(string name, long indexRcu) => new()
    {
        TableName = name,
        AttributeDefinitions = [new("sku", ScalarAttributeType.S), new("warehouse", ScalarAttributeType.S)],
        KeySchema = [new("sku", KeyType.HASH)],
        BillingMode = BillingMode.PROVISIONED,
        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 2, WriteCapacityUnits = 2 },
        GlobalSecondaryIndexes =
        [
            new GlobalSecondaryIndex
            {
                IndexName = "by-warehouse",
                KeySchema = [new("warehouse", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = indexRcu, WriteCapacityUnits = 1 },
            },
        ],
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>
    /// A GSI provisioned with 1 read unit is created, while the same table with 0 GSI read units
    /// is refused naming only that member, and no table of that name comes to exist.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-gsi-read-capacity-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var accepted = FidelityContext.UniqueName("sim2real-gsircu-ok-");
        var refused = FidelityContext.UniqueName("sim2real-gsircu-no-");
        await ddb.CreateTableAsync(TableSpec(accepted, 1));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, accepted, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(accepted, delaySeconds: 2, maxAttempts: 150);

        // The index reaches ACTIVE with the table; poll until it does.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(300);
        var pause = 1.0;
        List<GlobalSecondaryIndexDescription> indexes;
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(accepted)).Table;
            indexes = table.GlobalSecondaryIndexes ?? [];
            if (indexes.Count > 0 && indexes[0].IndexStatus?.Value == "ACTIVE")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"index never became ACTIVE: {Py.Repr(indexes.Select(i => i.IndexStatus))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 15.0);
        }

        var names = indexes.Select(i => i.IndexName).ToList();
        Ensure(names.SequenceEqual(["by-warehouse"]), $"accepted table lists indexes {Py.Repr(names)}");
        var throughput = indexes[0].ProvisionedThroughput;
        Ensure((throughput.ReadCapacityUnits, throughput.WriteCapacityUnits) == (1, 1),
            $"index throughput is {Py.Repr((throughput.ReadCapacityUnits, throughput.WriteCapacityUnits))}, expected 1 read and 1 write unit");

        // A target that wrongly accepts the create must not leak the table.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 150));
        // The SDK would stop 0 before sending it; the refusal graded here is the service's.
        var raw = ctx.Dynamo;
        var got = await DynamoDbTableChecks.RefusalOf(() => raw.CreateTableAsync(TableSpec(refused, ZeroUnits)),
            answer => $"the request was expected to be refused but returned {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value '0' at "
            + "'globalSecondaryIndexes.1.member.provisionedThroughput.readCapacityUnits' "
            + "failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"0 GSI read units: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(refused);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(refused), $"after the refused create DescribeTable answered {Py.Repr(absent)}");
    }
}
