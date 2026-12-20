using Amazon.DynamoDBv2;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the PartiQL capacity checks repeat in their own helpers: a wait bounded by the runner's
/// remaining time, and polling until the table is ACTIVE in a billing mode.
/// </summary>
public static class DynamoDbCapacityChecks
{
    /// <summary><c>max(10, min(want, time_left() - 30))</c>.</summary>
    public static double Window(FidelityContext ctx, double want)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(10.0, Math.Min(want, ctx.TimeLeftSeconds - 30.0));
    }

    /// <summary>Poll until the table is ACTIVE in billing mode <paramref name="mode"/>.</summary>
    public static async Task Settle(IAmazonDynamoDB ddb, string table, string mode, double budgetSeconds)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var stop = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var billing = desc.BillingModeSummary?.BillingMode?.Value ?? "PROVISIONED";
            if (desc.TableStatus == "ACTIVE" && billing == mode)
            {
                return;
            }

            if (FidelityTime.UtcNow > stop)
            {
                throw Fail(
                    $"table was {Py.Repr(desc.TableStatus?.Value)} in mode {Py.Repr(billing)} after {budgetSeconds:F0}s, " +
                    $"expected ACTIVE in {Py.Repr(mode)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

/// <summary>What the restore checks repeat in their own helpers: a backing-off poll and a table's status.</summary>
public static class DynamoDbRestoreChecks
{
    /// <summary>
    /// The checks' <c>_wait</c> / <c>_poll</c>: <paramref name="read"/> until <paramref name="done"/>
    /// holds, pausing from 1 s up to 10 s (×1.5 each time), within <c>max(0, min(cap, time_left() - 30))</c>.
    /// </summary>
    public static async Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what, double cap)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(0.0, Math.Min(cap, ctx.TimeLeftSeconds - 30.0)));
        var pause = 1.0;
        while (true)
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{what} not reached; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 10.0);
        }
    }

    /// <summary>The table's status, or <see langword="null"/> once DescribeTable no longer finds it.</summary>
    public static async Task<string?> Status(IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        try
        {
            return (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
        }
        catch (Amazon.DynamoDBv2.Model.ResourceNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The checks' <c>_drop_table</c>: delete once the table is out of CREATING, then wait until it is gone.</summary>
    public static Func<Task> DropTableOnceRestored(FidelityContext ctx, IAmazonDynamoDB ddb, string name) => async () =>
    {
        await Poll(ctx, () => Status(ddb, name), s => s != "CREATING", $"{name} settled", 900);
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (Amazon.DynamoDBv2.Model.ResourceNotFoundException)
        {
        }

        await Poll(ctx, () => Status(ddb, name), s => s is null, $"{name} deleted", 300);
    };
}
