// Translated from behavioral/s3/check_replication_time_minutes_other_than_fifteen_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-minutes-other-than-fifteen-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeMinutesOtherThanFifteenRejected
{
    private static readonly Tag BucketTag = new() { Key = "sim2real", Value = "replication-time-minutes" };

    /// <summary>
    /// S3 Replication Time Control accepts only 15 minutes as its Time value: a rule asking for 30
    /// is refused and leaves the live replication configuration as it was, while 15 is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-minutes-other-than-fifteen-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The role outlives both buckets: the source's replication configuration names it. The check
        // creates it (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var role = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtc-role-"));
        var source = await VersionedBucket(ctx, s3, "sim2real-rtc-src-");
        var destination = await VersionedBucket(ctx, s3, "sim2real-rtc-dst-");
        var destArn = $"arn:aws:s3:::{destination}";

        var plain = Rule("plain", 1, "p/", destArn);
        await PutWithRoleRetry(ctx, () => S3Fidelity.PutReplication(s3, source, role, plain));
        Ensure((await Rules(s3, source)).Keys.Order().SequenceEqual(["plain"]), "the base rule did not read back");

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, role, plain, Rule("timed", 2, "rt/", destArn, rtcMinutes: 30)),
            "the call was accepted");
        Ensure(
            (refused.Code, refused.Message) == ("InvalidArgument", "Invalid time minute value"),
            $"a ReplicationTime of 30 minutes answered {S3Fidelity.Repr((refused.Code, refused.Message))}");

        var afterRefusal = await Rules(s3, source);
        Ensure(
            afterRefusal.Keys.Order().SequenceEqual(["plain"]),
            $"the refused configuration changed the live rules to [{string.Join(", ", afterRefusal.Keys.Order().Select(Py.Repr))}]");
        Ensure(
            afterRefusal["plain"].Destination.ReplicationTime is null,
            $"the live rule gained ReplicationTime: {S3Fidelity.RtcRepr(afterRefusal["plain"].Destination.ReplicationTime)}");

        await S3Fidelity.PutReplication(s3, source, role, plain, Rule("timed", 2, "rt/", destArn, rtcMinutes: 15));
        var live = await Rules(s3, source);
        Ensure(
            live.Keys.Order().SequenceEqual(["plain", "timed"]),
            $"after the 15-minute rule the rules are [{string.Join(", ", live.Keys.Order().Select(Py.Repr))}]");
        var timed = live["timed"].Destination;
        Ensure(
            S3Fidelity.RtcTimeIs(timed.ReplicationTime, "Enabled", 15),
            $"the accepted rule reads back ReplicationTime {S3Fidelity.RtcRepr(timed.ReplicationTime)}");
        Ensure(
            S3Fidelity.RtcMetricsIs(timed.Metrics, "Enabled", 15),
            $"the accepted rule reads back Metrics {S3Fidelity.RtcRepr(timed.Metrics)}");
    }

    private static ReplicationRule Rule(string ruleId, int priority, string prefix, string destinationArn, int? rtcMinutes = null)
    {
        var destination = new ReplicationDestination { BucketArn = destinationArn };
        if (rtcMinutes is { } minutes)
        {
            destination.ReplicationTime = S3Fidelity.RtcTime("Enabled", minutes);
            destination.Metrics = S3Fidelity.RtcMetrics("Enabled", 15);
        }

        return new ReplicationRule
        {
            Id = ruleId,
            Priority = priority,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter { Prefix = prefix },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = destination,
        };
    }

    /// <summary>PutBucketReplication, retried only while the new role is not yet visible to S3.</summary>
    private static async Task PutWithRoleRetry(FidelityContext ctx, Func<Task> put)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || !(error.Message ?? "").Contains("role", StringComparison.OrdinalIgnoreCase)
                || attempt == 7 || ctx.TimeLeftSeconds < 60)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 15)));
        }
    }

    private static async Task<Dictionary<string, ReplicationRule>> Rules(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules
            .ToDictionary(r => r.Id, StringComparer.Ordinal);

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [BucketTag] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
