// Translated from behavioral/s3/check_replication_metrics_event_threshold_of_sixteen_minutes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-metrics-event-threshold-of-sixteen-minutes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationMetricsEventThresholdOfSixteenMinutesRejected
{
    private const string Check = "replication-metrics-event-threshold-of-sixteen-minutes-rejected";

    /// <summary>
    /// S3 refuses a replication metrics EventThreshold of 16 minutes and stores nothing, while the
    /// same rule with a 15-minute EventThreshold is accepted and reads back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-metrics-event-threshold-of-sixteen-minutes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var src = await VersionedBucket(ctx, "sim2real-evt16-src-");
        var dst = await VersionedBucket(ctx, "sim2real-evt16-dst-");

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-evt16-role-"));

        Task Put(int thresholdMinutes) => S3Fidelity.PutReplication(s3, src, roleArn, new ReplicationRule
        {
            Id = "rtc",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter { Prefix = "" },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination
            {
                BucketArn = $"arn:aws:s3:::{dst}",
                ReplicationTime = new ReplicationTime
                {
                    Status = ReplicationTimeStatus.Enabled,
                    Time = new ReplicationTimeValue { Minutes = 15 },
                },
                Metrics = new Metrics
                {
                    Status = MetricsStatus.Enabled,
                    EventThreshold = new ReplicationTimeValue { Minutes = thresholdMinutes },
                },
            },
        });

        var error = await S3Fidelity.Error(() => Put(16), "the call was expected to be refused but returned a success");
        var got = (error.Code, error.Message);
        Ensure(
            got == ("InvalidArgument", "Invalid event threshold minute value"),
            $"an EventThreshold of 16 minutes answered {S3Fidelity.Repr(got)}");

        var absent = await ReplicationReadBack.GetRefusal(ctx, src);
        Ensure(
            absent == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr(absent)}; no rule should be stored");

        await AcceptWhenRoleVisible(ctx, () => Put(15));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = src })).Configuration;
        Ensure(stored.Role == roleArn, "the stored Role is not the role the rule was put with");
        var rules = stored.Rules;
        Ensure(rules.Count == 1, $"expected one stored rule, got {rules.Count}");
        var dest = rules[0].Destination;
        Ensure(dest.BucketArn == $"arn:aws:s3:::{dst}", $"stored destination {Py.Repr(dest.BucketArn)}");
        var metrics = dest.Metrics is null ? "None" : MetricsRepr(dest.Metrics);
        Ensure(
            metrics == "{'Status': 'Enabled', 'EventThreshold': {'Minutes': 15}}",
            $"stored Metrics {metrics}; expected Enabled with a 15-minute threshold");
        var time = dest.ReplicationTime is null
            ? "None"
            : $"{{'Status': {Py.Repr(dest.ReplicationTime.Status?.Value)}, 'Time': {{'Minutes': {Py.Repr(dest.ReplicationTime.Time?.Minutes)}}}}}";
        Ensure(time == "{'Status': 'Enabled', 'Time': {'Minutes': 15}}", $"stored ReplicationTime {time}");
    }

    private static string MetricsRepr(Metrics metrics) =>
        metrics.EventThreshold is null
            ? $"{{'Status': {Py.Repr(metrics.Status?.Value)}}}"
            : $"{{'Status': {Py.Repr(metrics.Status?.Value)}, 'EventThreshold': {{'Minutes': {Py.Repr(metrics.EventThreshold.Minutes)}}}}}";

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>Run <paramref name="call"/>; a just-created role may not be visible yet, so retry a bounded few times.</summary>
    private static async Task AcceptWhenRoleVisible(FidelityContext ctx, Func<Task> call)
    {
        var limit = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (error.Code is not ("InvalidArgument" or "AccessDenied")
                || !(error.Message ?? "").Contains("role", StringComparison.OrdinalIgnoreCase)
                || attempt == 7
                || clock.Elapsed.TotalSeconds > limit)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 8.0)));
        }
    }
}
