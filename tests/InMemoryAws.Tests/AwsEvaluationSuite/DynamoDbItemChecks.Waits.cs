using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The waits the item-level checks compute from <c>ctx.time_left()</c>, and the table cleanups
/// that back off or poll until the table is gone.
/// </summary>
public static partial class DynamoDbItemChecks
{
    /// <summary>
    /// The checks' <c>_wait_s</c>: seconds a wait may take, what the budget leaves less
    /// <paramref name="reserve"/>, never below <paramref name="floor"/>.
    /// </summary>
    public static double WaitSeconds(FidelityContext ctx, double reserve = 20.0, double floor = 30.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(floor, ctx.TimeLeftSeconds - reserve);
    }

    /// <summary>
    /// The checks' <c>_wait_budget</c>: seconds a table wait may take, the budget less 30 seconds,
    /// kept between 10 and 120.
    /// </summary>
    public static double WaitBudget(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(10.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
    }

    /// <summary>
    /// The checks' <c>_drop_table</c> that backs off: DeleteTable up to eight times, waiting 1, 2, 4,
    /// then 8 seconds after each <c>ResourceInUseException</c> (a table still settling);
    /// <c>ResourceNotFoundException</c> means it is already gone.
    /// </summary>
    public static Func<Task> DropTableBackingOff(IAmazonDynamoDB ddb, string table) => async () =>
    {
        var pause = 1.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 8.0);
        }
    };

    /// <summary>
    /// The checks' <c>_drop_table(ddb, ctx, name)</c>: DeleteTable (already gone is fine), then
    /// DescribeTable every 2 seconds until it answers <c>ResourceNotFoundException</c>, for at most
    /// the time left, kept between 30 and 120 seconds.
    /// </summary>
    public static async Task DropTableUntilGone(FidelityContext ctx, IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ddb);
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds)));
        while (FidelityTime.UtcNow < deadline)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("table still present after its delete; deadline passed");
    }

    /// <summary>
    /// The checks' <c>_drop_table</c> that lets a table settle first: when the table is not already
    /// DELETING, wait for it to exist (ACTIVE) and DeleteTable it; then wait until it is gone, with
    /// the <c>table_exists</c> and <c>table_not_exists</c> waiters at a 2-second delay. A table already
    /// gone is fine.
    /// </summary>
    public static Func<Task> DropTableOnceSettled(IAmazonDynamoDB ddb, string name, int maxAttempts = 90) => async () =>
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

        if (status != "DELETING")
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: maxAttempts);
            await ddb.DeleteTableAsync(name);
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: maxAttempts);
    };

    /// <summary>
    /// The checks' <c>_drop_table</c> that polls: DeleteTable (already gone is fine), then DescribeTable
    /// every 2 seconds until it answers <c>ResourceNotFoundException</c>, failing with
    /// <c>table still present {seconds}s after DeleteTable</c> once <paramref name="seconds"/> have passed.
    /// </summary>
    public static Func<Task> DropTablePolling(IAmazonDynamoDB ddb, string table, double seconds = 240) => async () =>
    {
        try
        {
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(seconds);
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

            Ensure(FidelityTime.UtcNow <= deadline, $"table still present {seconds}s after DeleteTable");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    };
}
