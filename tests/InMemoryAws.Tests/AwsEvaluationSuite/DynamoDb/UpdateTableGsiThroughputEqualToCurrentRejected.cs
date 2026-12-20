// Translated from behavioral/dynamodb/check_update_table_gsi_throughput_equal_to_current_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-throughput-equal-to-current-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiThroughputEqualToCurrentRejected
{
    private const string Check = "update-table-gsi-throughput-equal-to-current-rejected";

    /// <summary>
    /// UpdateTable refuses a global secondary index throughput update equal to the index's current
    /// value and leaves it as it was, while a changed value is applied and then becomes the new floor.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-throughput-equal-to-current-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-gsiunits-");

        Func<Task<UpdateTableResponse>> GsiUpdate(int units) => () => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Update = new UpdateGlobalSecondaryIndexAction
                    {
                        IndexName = IndexName,
                        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = units, WriteCapacityUnits = units },
                    },
                },
            ],
        });

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("region", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = IndexName,
                    KeySchema = [new KeySchemaElement("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));

        var before = await SettledIndex(ddb, table);
        Ensure(Units(before) == (1, 1), $"index created at 1/1 reads {Py.Repr(Units(before))}");

        static string Accepted(string result) => $"expected the update to be refused, but it succeeded: {result}";
        var got = await RefusedWith(GsiUpdate(1), Accepted);
        Ensure(
            Py.Equal(got, ("ValidationException", NoChange(1))),
            $"an index update equal to the current 1/1 must be refused as a no-op, got {Py.Repr(got)}");
        var unchanged = await SettledIndex(ddb, table);
        Ensure(Units(unchanged) == (1, 1), $"the refused update must leave the index at 1/1, DescribeTable reads {Py.Repr(Units(unchanged))}");

        // The legal neighbour: a changed value is accepted and read back.
        var accepted = await GsiUpdate(2)();
        Ensure(
            accepted.TableDescription.TableName == table,
            $"UpdateTable answered for {Py.Repr(accepted.TableDescription.TableName)}");
        var raised = await SettledIndex(ddb, table);
        Ensure(Units(raised) == (2, 2), $"after the accepted update the index must read 2/2, DescribeTable reads {Py.Repr(Units(raised))}");

        var again = await RefusedWith(GsiUpdate(2), Accepted);
        Ensure(
            Py.Equal(again, ("ValidationException", NoChange(2))),
            $"once raised, repeating 2/2 must be refused as a no-op naming the new value, got {Py.Repr(again)}");
    }

    private const string IndexName = "by-region";

    private static string NoChange(int units) =>
        $"The provisioned throughput for the index {IndexName} will not change. The requested " +
        $"value equals the current value. Current ReadCapacityUnits provisioned for index " +
        $"{IndexName}: {units}. Requested ReadCapacityUnits: {units}. Current WriteCapacityUnits " +
        $"provisioned for index {IndexName}: {units}. Requested WriteCapacityUnits: {units}. " +
        "Refer to the Amazon DynamoDB Developer Guide for current limits and how to request " +
        "higher limits.";

    private static (long? Read, long? Write) Units(GlobalSecondaryIndexDescription index) =>
        (index.ProvisionedThroughput.ReadCapacityUnits, index.ProvisionedThroughput.WriteCapacityUnits);

    private static async Task<GlobalSecondaryIndexDescription> SettledIndex(IAmazonDynamoDB ddb, string table, double budgetS = 300.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        TableDescription? last = null;
        while (FidelityTime.UtcNow < deadline)
        {
            last = (await ddb.DescribeTableAsync(table)).Table;
            var index = last.GlobalSecondaryIndexes[0];
            if (last.TableStatus == TableStatus.ACTIVE && index.IndexStatus == IndexStatus.ACTIVE)
            {
                return index;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail($"table and index not ACTIVE within {budgetS}s; last status {last?.TableStatus?.Value}");
    }
}
