// Translated from behavioral/dynamodb/check_create_table_index_warm_throughput_below_initial_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTableChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-index-warm-throughput-below-initial-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableIndexWarmThroughputBelowInitialRejected
{
    private const string Check = "create-table-index-warm-throughput-below-initial-rejected";
    private const string Guide =
        "https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/" +
        "on-demand-capacity-mode.html#on-demand-capacity-mode-initial";

    /// <summary>
    /// CreateTable on demand refuses a global secondary index WarmThroughput one read or one write
    /// unit below the initial rate an on-demand index reports, and creates no table for either.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-index-warm-throughput-below-initial-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        const string index = "by-region";

        // Positive control: the same table without an index WarmThroughput is created, and its index
        // reports the on-demand initial rate the refused requests are built from.
        var controlName = FidelityContext.UniqueName("sim2real-gsiwarm-ok-");
        await ddb.CreateTableAsync(TableRequest(controlName, index, null));
        ctx.OnCleanup(DropTable(ddb, controlName));
        await ddb.WaitForTableExists(controlName, delaySeconds: 2, maxAttempts: 120);
        var budget = Cap(ctx, 240.0, 30.0, 5.0);
        var gsi = (await Until(
            async () => ((await ddb.DescribeTableAsync(controlName)).Table.GlobalSecondaryIndexes ?? []).Find(g => g.IndexName == index),
            found => found?.IndexStatus?.Value == "ACTIVE",
            budget,
            found => $"index {Py.Repr(index)} not ACTIVE within {Py.Repr(budget)}s: {Py.Repr(found?.IndexStatus)}"))!;
        var initialRead = gsi.WarmThroughput?.ReadUnitsPerSecond;
        var initialWrite = gsi.WarmThroughput?.WriteUnitsPerSecond;
        foreach (var (label, value) in new[] { ("read", initialRead), ("write", initialWrite) })
        {
            Ensure(
                value is > 1,
                $"the control index reports {label} warm throughput {Py.Repr(value)}; expected an integer " +
                $"above one in {Py.Repr((initialRead, initialWrite))}");
        }

        var cases = new[]
        {
            ("ReadUnitsPerSecond", initialRead - 1, initialWrite, "sim2real-gsiwarm-r-"),
            ("WriteUnitsPerSecond", initialRead, initialWrite - 1, "sim2real-gsiwarm-w-"),
        };
        foreach (var (member, read, write, prefix) in cases)
        {
            var refusedName = FidelityContext.UniqueName(prefix);
            var request = TableRequest(refusedName, index, new WarmThroughput { ReadUnitsPerSecond = read, WriteUnitsPerSecond = write });
            // Registered first: a create that is wrongly accepted still leaves a table to delete.
            ctx.OnCleanup(DropTable(ddb, refusedName));
            var got = await RefusedWith(
                () => ddb.CreateTableAsync(request),
                result => $"the call was expected to be refused but returned {result}");
            var expected = (
                "ValidationException",
                $"One or more parameter values were invalid: Requested {member} for " +
                $"WarmThroughput for index {index} is lower than initial throughput for OnDemand. " +
                $"See: {Guide}");
            Ensure(
                got == expected,
                $"an index WarmThroughput {member} one below the initial rate answered {Py.Repr(got)}");

            var missing = await ddb.DescribeTableRefusal(refusedName);
            Ensure(
                missing == TableNotFound(refusedName),
                $"after the refused {member} create DescribeTable answered {Py.Repr(missing)}");
        }
    }

    private static CreateTableRequest TableRequest(string name, string index, WarmThroughput? warm) => new()
    {
        TableName = name,
        AttributeDefinitions = [new AttributeDefinition("sku", ScalarAttributeType.S), new AttributeDefinition("region", ScalarAttributeType.S)],
        KeySchema = [new KeySchemaElement("sku", KeyType.HASH)],
        GlobalSecondaryIndexes =
        [
            new GlobalSecondaryIndex
            {
                IndexName = index,
                KeySchema = [new KeySchemaElement("region", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                WarmThroughput = warm,
            },
        ],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };
}
