// Translated from behavioral/dynamodb/check_vvd_on_demand_table_with_provisioned_throughput_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-on-demand-table-with-provisioned-throughput-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdOnDemandTableWithProvisionedThroughputRejected
{
    private const string Check = "vvd-on-demand-table-with-provisioned-throughput-rejected";

    /// <summary>
    /// Poll DescribeTable until the table is ACTIVE; return the settled BillingMode.
    /// BillingModeSummary is absent until a table has been PAY_PER_REQUEST at least once, so its
    /// absence on an ACTIVE table means PROVISIONED.
    /// </summary>
    private static async Task<string?> WaitBillingMode(IAmazonDynamoDB ddb, string name, string want, double deadlineSeconds = 240)
    {
        var end = FidelityTime.UtcNow + TimeSpan.FromSeconds(deadlineSeconds);
        while (FidelityTime.UtcNow < end)
        {
            var t = (await ddb.DescribeTableAsync(name)).Table;
            if (t.TableStatus?.Value == "ACTIVE")
            {
                return t.BillingModeSummary is { } summary ? summary.BillingMode?.Value : "PROVISIONED";
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"{name} never settled to ACTIVE within {deadlineSeconds:0}s, still {want} pending");
    }

    /// <summary>
    /// A PROVISIONED table switched to PAY_PER_REQUEST while still naming a ProvisionedThroughput
    /// block is refused with ValidationException and stays PROVISIONED; the identical switch without
    /// the stray block then succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-on-demand-table-with-provisioned-throughput-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-bill-");
        ctx.OnCleanup(() => VvdTables.Drop(ddb, name));
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            Tags = [new Tag { Key = "sim2real-check", Value = Check }],
            AttributeDefinitions = [new("PK", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH)],
        });
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 250);
        var mode = await WaitBillingMode(ddb, name, "PROVISIONED");
        Ensure(mode == "PROVISIONED", $"positive control: the new table bills as {Py.Repr(mode)}");

        var (code, message) = await TableInventory.Error(() => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
        }));
        Ensure(code == "ValidationException", $"switch with a stray throughput block raised {Py.Repr(code)}");
        const string expected =
            "One or more parameter values were invalid: ProvisionedThroughput cannot be specified "
            + "when BillingMode is PAY_PER_REQUEST";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        mode = await WaitBillingMode(ddb, name, "PROVISIONED");
        Ensure(mode == "PROVISIONED", $"the refused switch must leave the table provisioned, got {Py.Repr(mode)}");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, BillingMode = BillingMode.PAY_PER_REQUEST });
        mode = await WaitBillingMode(ddb, name, "PAY_PER_REQUEST");
        Ensure(mode == "PAY_PER_REQUEST", $"the restored switch bills as {Py.Repr(mode)}");
    }
}
