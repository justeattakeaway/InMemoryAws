// Translated from behavioral/dynamodb/check_ddb_wf_warm_throughput_defaults_applied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-warm-throughput-defaults-applied</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfWarmThroughputDefaultsApplied
{
    private const string Check = "ddb-wf-warm-throughput-defaults-applied";

    private const double BackfillBudgetSeconds = 1500;

    private const double DropSettleSeconds = 900;

    /// <summary>
    /// A GlobalSecondaryIndex created by UpdateTable on an ACTIVE on-demand table reaches ACTIVE
    /// reporting the documented WarmThroughput default: 12000 read and 4000 write units per second, ACTIVE.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the index until time_left() - 60 s, floored at 1 s, which under the runner's 60-second emulator budget is shorter than the index build the context simulates (DynamoDbTransitionDelay, 2 s), so it gives up while the index is CREATING")]
    [DisplayName("dynamodb.ddb-wf-warm-throughput-defaults-applied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Online index creation takes about 9 min on AWS; the wait fits within the suite's 1800 s budget.
        var name = FidelityContext.UniqueName("sim2real-ddbwf-warm-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        });
        // A CREATING/UPDATING index refuses DeleteTable, so wait (bounded) for it to settle first.
        ctx.OnCleanup(async () =>
        {
            await PollUntilActive(ddb, name, DropSettleSeconds);
            await ddb.DeleteTableAsync(name);
        });
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 250);

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("workflowId", ScalarAttributeType.S)],
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Create = new CreateGlobalSecondaryIndexAction
                    {
                        IndexName = WfIndex,
                        KeySchema = [new KeySchemaElement("workflowId", KeyType.HASH)],
                        Projection = new Projection { ProjectionType = ProjectionType.ALL },
                    },
                },
            ],
        });

        var waitSeconds = Math.Max(1.0, Math.Min(BackfillBudgetSeconds, ctx.TimeLeftSeconds - 60.0));
        var gsi = await PollUntilActive(ddb, name, waitSeconds);
        Ensure(gsi is not null, $"WorkflowIndex did not reach ACTIVE within {waitSeconds:F0}s");

        var warm = gsi.WarmThroughput;
        var warmRepr = warm is null
            ? "None"
            : $"{{'ReadUnitsPerSecond': {Py.Repr(warm.ReadUnitsPerSecond)}, 'WriteUnitsPerSecond': {Py.Repr(warm.WriteUnitsPerSecond)}, 'Status': {Py.Repr(warm.Status?.Value)}}}";
        Ensure(
            warm is { ReadUnitsPerSecond: 12000, WriteUnitsPerSecond: 4000 } && warm.Status == IndexStatus.ACTIVE,
            $"index {Py.Repr(gsi.IndexName)}, added after the table was already ACTIVE, reports " +
            $"WarmThroughput {warmRepr} once ACTIVE; expected {{'ReadUnitsPerSecond': 12000, 'WriteUnitsPerSecond': 4000, 'Status': 'ACTIVE'}}");
    }

    /// <summary><c>_poll_until_active</c>: the WorkflowIndex once it reports ACTIVE, or null if it never does within the budget.</summary>
    private static async Task<GlobalSecondaryIndexDescription?> PollUntilActive(Amazon.DynamoDBv2.IAmazonDynamoDB ddb, string name, double budgetSeconds)
    {
        var clock = FidelityTime.StartNew();
        while (clock.Elapsed.TotalSeconds < budgetSeconds)
        {
            var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
            var gsi = (desc.GlobalSecondaryIndexes ?? []).FirstOrDefault(i => i.IndexName == WfIndex);
            if (gsi is not null && gsi.IndexStatus == IndexStatus.ACTIVE)
            {
                return gsi;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        return null;
    }
}
