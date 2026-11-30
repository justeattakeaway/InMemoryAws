// Translated from behavioral/dynamodb/check_gsi_write_capacity_update_below_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gsi-write-capacity-update-below-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GsiWriteCapacityUpdateBelowOneRejected
{
    private const string Check = "gsi-write-capacity-update-below-one-rejected";
    private const double IndexWaitSeconds = 600.0;

    /// <summary>
    /// Updating a provisioned global secondary index to 0 write capacity units is refused and
    /// leaves its capacity as it was, while the boundary value 1 is accepted and described back.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gsi-write-capacity-update-below-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Config(parameter_validation=False): the .NET SDK doesn't validate client-side.
        var wire = ddb;
        var table = FidelityContext.UniqueName("sim2real-gsiwcu-");
        const string index = "by-owner";

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("owner", ScalarAttributeType.S),
            ],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = index,
                    KeySchema = [new KeySchemaElement("owner", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 2, WriteCapacityUnits = 2 },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableOnceSettled(ddb, table));
        var before = await IndexOnceActive(ddb, table, index);
        Ensure(Capacity(before) == (2, 2), $"the new index has capacity {Py.Repr(Capacity(before))}");

        var got = (await Refusal(
            () => wire.UpdateTableAsync(new UpdateTableRequest
            {
                TableName = table,
                GlobalSecondaryIndexUpdates = [Update(index, 2, 0)],
            }),
            answer => $"the request was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        var want = (
            "ValidationException",
            "1 validation error detected: Value '0' at" +
            " 'globalSecondaryIndexUpdates.1.member.update.provisionedThroughput.writeCapacityUnits'" +
            " failed to satisfy constraint: Member must have value greater than or equal to 1");
        Ensure(got == want, $"WriteCapacityUnits 0 on the index gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var unchanged = await IndexOnceActive(ddb, table, index);
        Ensure(
            Capacity(unchanged) == (2, 2),
            $"after the refused update the index capacity is {Py.Repr(Capacity(unchanged))}, expected (2, 2)");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, GlobalSecondaryIndexUpdates = [Update(index, 2, 1)] });
        var lowered = await IndexOnceActive(ddb, table, index);
        Ensure(
            Capacity(lowered) == (2, 1),
            $"after updating to 1 write unit the index capacity is {Py.Repr(Capacity(lowered))}, expected (2, 1)");
        var basePt = (await ddb.DescribeTableAsync(table)).Table.ProvisionedThroughput;
        Ensure(
            (basePt.ReadCapacityUnits, basePt.WriteCapacityUnits) == (1, 1),
            $"an index-only update changed the table capacity to {Py.Repr(new Dictionary<string, object?> { ["ReadCapacityUnits"] = basePt.ReadCapacityUnits, ["WriteCapacityUnits"] = basePt.WriteCapacityUnits })}");
    }

    private static GlobalSecondaryIndexUpdate Update(string index, long read, long write) => new()
    {
        Update = new UpdateGlobalSecondaryIndexAction
        {
            IndexName = index,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = read, WriteCapacityUnits = write },
        },
    };

    private static (long?, long?) Capacity(GlobalSecondaryIndexDescription index) =>
        (index.ProvisionedThroughput.ReadCapacityUnits, index.ProvisionedThroughput.WriteCapacityUnits);

    /// <summary>The check's <c>_index_once_active</c>: the named index's description once it and its table are ACTIVE.</summary>
    private static async Task<GlobalSecondaryIndexDescription> IndexOnceActive(IAmazonDynamoDB ddb, string table, string index)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(IndexWaitSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var match = (desc.GlobalSecondaryIndexes ?? []).Where(g => g.IndexName == index).ToList();
            Ensure(match.Count == 1, $"DescribeTable lists {match.Count} indexes named {Py.Repr(index)}");
            if (desc.TableStatus?.Value == "ACTIVE" && match[0].IndexStatus?.Value == "ACTIVE")
            {
                return match[0];
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"table {Py.Repr(desc.TableStatus)}, index {Py.Repr(match[0].IndexStatus)} did not settle");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
