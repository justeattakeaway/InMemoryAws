using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The waits of the v1.0.4 update and condition checks: their <c>budget_s</c>, the
/// <c>_until_active</c> that names it, and the <c>_drop</c> cleanup that polls within it.
/// </summary>
public static partial class DynamoDbItemChecks
{
    /// <summary><c>max(30.0, (ctx.time_left() or 300.0) - 60.0)</c>.</summary>
    public static double BudgetSeconds(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(30.0, (ctx.TimeLeftSeconds is var left and > 0 ? left : 300.0) - 60.0);
    }

    /// <summary>
    /// The checks' <c>_until_active(ddb, name, budget_s)</c>: DescribeTable every 2 seconds until
    /// ACTIVE, failing with <c>table still {status!r} after {budget_s:.0f}s</c>.
    /// </summary>
    public static Task UntilActiveWithin(this IAmazonDynamoDB ddb, string table, double budgetSeconds) =>
        ddb.UntilActive(
            table,
            budgetSeconds,
            status => $"table still {Py.Repr(status)} after {budgetSeconds:0}s");

    /// <summary>
    /// The checks' <c>_drop(ddb, name, budget_s)</c>: DeleteTable (already gone is fine), then
    /// DescribeTable every 2 seconds until it answers <c>ResourceNotFoundException</c>, failing with
    /// <c>table {name!r} still listed {budget_s:.0f}s after delete</c>.
    /// </summary>
    public static Func<Task> DropTableWithin(IAmazonDynamoDB ddb, string name, double budgetSeconds) => async () =>
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {Py.Repr(name)} still listed {budgetSeconds:0}s after delete");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    };

    /// <summary>The (code, message) <paramref name="call"/> is refused with; a success fails with <paramref name="accepted"/>.</summary>
    public static async Task<(string? Code, string? Message)> RefusedWith<T>(Func<Task<T>> call, Func<string, string> accepted)
        where T : class => (await Refusal(call, accepted)).CodeAndMessage();
}
