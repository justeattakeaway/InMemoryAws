// Translated from behavioral/dynamodb/check_update_table_enabled_with_overrides_on_regional_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-enabled-with-overrides-on-regional-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class UpdateTableEnabledWithOverridesOnRegionalTableRejected
{
    private const string Check = "update-table-enabled-with-overrides-on-regional-table-rejected";
    private const string None = "<not reported>";

    /// <summary>
    /// UpdateTable refuses settings replication ENABLED_WITH_OVERRIDES on a single-Region table
    /// with ValidationException and leaves its mode unset, while ENABLED on the same table applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-enabled-with-overrides-on-regional-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var budget = Math.Max(20.0, Math.Min(120.0, (ctx.TimeLeftSeconds - 120.0) / 3));

        var name = FidelityContext.UniqueName("sim2real-ddb-gtsr-ewo-");
        await ddb.CreateKeyedTable(name, "sku", Check);
        ctx.OnCleanup(CleanupTable(ddb, name));
        var before = await WhenActive(ddb, name, None, budget);
        Ensure(
            Uuid().IsMatch(before.TableId ?? ""),
            $"DescribeTable reported a TableId of {(before.TableId ?? "").Length} characters, not a UUID");

        const string Mode = "ENABLED_WITH_OVERRIDES";
        var got = await RefusedWith(
            () => ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, GlobalTableSettingsReplicationMode = Mode }),
            answer => $"the update was expected to be refused, but it answered {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"Value '{Mode}'  at 'GlobalTableSettingsReplicationMode' failed to satisfy constraint: " +
            "Only ENABLED and DISABLED settings replication are supported for a Regional Table.");
        Ensure(got == want, $"UpdateTable with {Py.Repr(Mode)} answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var after = await WhenActive(ddb, name, None, budget);
        Ensure(after.TableId == before.TableId, "the refused update replaced the table");
        Ensure(after.Replicas is null, $"the refused update left replicas {Py.Repr(after.Replicas?.Select(r => r.RegionName).ToList())}");

        var ok = await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, GlobalTableSettingsReplicationMode = "ENABLED" });
        var answered = ok.TableDescription.GlobalTableSettingsReplicationMode?.Value ?? None;
        Ensure(answered == "ENABLED", $"UpdateTable with ENABLED answered mode {Py.Repr(answered)}");
        var applied = await WhenActive(ddb, name, "ENABLED", budget);
        Ensure(applied.TableId == before.TableId, "applying ENABLED replaced the table");
    }

    [GeneratedRegex(@"\A[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z")]
    private static partial Regex Uuid();

    /// <summary>Wait for the table to leave CREATING or UPDATING, delete it and wait until it is gone.</summary>
    private static Func<Task> CleanupTable(IAmazonDynamoDB ddb, string name) => async () =>
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(150);
        while (FidelityTime.UtcNow < deadline)
        {
            string? status;
            try
            {
                status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (status is "ACTIVE" or "DELETING")
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        await DropTable(ddb, name, waitMaxAttempts: 90)();
    };

    /// <summary>Poll DescribeTable until the table is ACTIVE and reports settings mode <paramref name="want"/>.</summary>
    private static async Task<TableDescription> WhenActive(IAmazonDynamoDB ddb, string name, string want, double budgetSeconds)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            var mode = table.GlobalTableSettingsReplicationMode?.Value ?? None;
            if (table.TableStatus?.Value == "ACTIVE" && mode == want)
            {
                return table;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(
                    $"table is {Py.Repr(table.TableStatus)} with settings mode {Py.Repr(mode)}; " +
                    $"expected ACTIVE with {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
