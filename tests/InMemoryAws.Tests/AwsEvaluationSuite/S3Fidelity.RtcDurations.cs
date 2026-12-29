using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the ports about S3 Replication Time Control durations left empty share.</summary>
public static class S3RtcDurations
{
    /// <summary>
    /// <c>_stored_rules(ctx, s3, bucket)</c>: the bucket's replication rules, read until an accepted
    /// configuration is visible.
    /// </summary>
    public static async Task<List<ReplicationRule>> StoredRules(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var budget = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if ((await S3Fidelity.ReplicationOrNone(ctx, s3, bucket))?.Rules is { } rules)
            {
                return rules;
            }

            Ensure(clock.Elapsed.TotalSeconds <= budget, "the accepted replication configuration never read back");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
