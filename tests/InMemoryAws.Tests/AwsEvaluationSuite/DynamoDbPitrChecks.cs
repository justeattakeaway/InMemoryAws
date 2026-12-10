using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the point-in-time recovery checks of v1.0.3 inline: <c>_drop_table</c>, <c>_set_pitr</c>
/// (UpdateContinuousBackups, waiting out <c>ContinuousBackupsUnavailableException</c>), <c>_pitr</c>
/// and <c>_await_pitr</c>.
/// </summary>
internal static class PitrChecks
{
    /// <summary>Delete the table and wait until it is gone; only not-found means already deleted.</summary>
    public static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>UpdateContinuousBackups, waiting out the documented not-yet-available answer of a new table.</summary>
    public static async Task SetPitr(IAmazonDynamoDB ddb, string table, PointInTimeRecoverySpecification spec)
    {
        var delay = 2.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                await ddb.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest { TableName = table, PointInTimeRecoverySpecification = spec });
                return;
            }
            catch (ContinuousBackupsUnavailableException) when (attempt != 9)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }
    }

    public static async Task<PointInTimeRecoveryDescription> Pitr(IAmazonDynamoDB ddb, string table) =>
        (await ddb.DescribeContinuousBackupsAsync(new DescribeContinuousBackupsRequest { TableName = table }))
            .ContinuousBackupsDescription.PointInTimeRecoveryDescription;

    /// <summary>Poll until PITR reports <paramref name="status"/> with RecoveryPeriodInDays <paramref name="days"/> (null: absent).</summary>
    public static async Task<PointInTimeRecoveryDescription> AwaitPitr(IAmazonDynamoDB ddb, string table, string status, int? days, double timeoutSeconds = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await Pitr(ddb, table);
            if (seen.PointInTimeRecoveryStatus?.Value == status && seen.RecoveryPeriodInDays == days)
            {
                return seen;
            }

            if (clock.Elapsed.TotalSeconds > timeoutSeconds)
            {
                throw Fail($"PITR never reported {status} with {Py.Repr(days)} days in {timeoutSeconds}s: {Repr(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>The description as boto3's dict shows its status and period.</summary>
    public static string Repr(PointInTimeRecoveryDescription d) =>
        $"{{'PointInTimeRecoveryStatus': {Py.Repr(d.PointInTimeRecoveryStatus?.Value)}, 'RecoveryPeriodInDays': {Py.Repr(d.RecoveryPeriodInDays)}}}";
}
