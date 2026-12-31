// Translated from behavioral/s3/check_replication_metrics_event_threshold_other_than_fifteen_minutes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-metrics-event-threshold-other-than-fifteen-minutes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationMetricsEventThresholdOtherThanFifteenMinutesRejected
{
    private const string Check = "replication-metrics-event-threshold-other-than-fifteen-minutes-rejected";

    /// <summary>
    /// PutBucketReplication refuses replication metrics whose EventThreshold is not 15 minutes and
    /// stores nothing; the same rule with an EventThreshold of 15 minutes is accepted and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.replication-metrics-event-threshold-other-than-fifteen-minutes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, s3, "sim2real-rtc-src-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-rtc-dst-");

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtc-role-"));

        // One threshold on each side of 15, so refusing only shorter or only longer windows fails.
        foreach (var minutes in new[] { 10, 20 })
        {
            var refused = await S3Fidelity.Error(
                () => Put(s3, source, roleArn, dest, minutes),
                "expected the call to be refused, but it succeeded");
            Ensure(
                (refused.Code, refused.Message) == ("InvalidArgument", "Invalid event threshold minute value"),
                $"an EventThreshold of {minutes} minutes gave {S3Fidelity.Repr((refused.Code, refused.Message))}");

            // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
            var absent = await S3Fidelity.RawError(ctx, "GET", $"{source}?replication");
            Ensure(
                (absent.Code, absent.Message) == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
                $"after the refused {minutes}-minute put, GetBucketReplication answered {S3Fidelity.Repr((absent.Code, absent.Message))}, " +
                "expected no configuration");
        }

        await PutWithPropagation(ctx, () => Put(s3, source, roleArn, dest, 15));
        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(
            rules.Select(r => r.Id).SequenceEqual(["rtc"]),
            $"stored rules are [{string.Join(", ", rules.Select(r => Py.Repr(r.Id)))}]");
        var stored = rules[0].Destination;
        Ensure(
            stored.Metrics is { } metrics && metrics.Status?.Value == "Enabled" && metrics.EventThreshold?.Minutes == 15,
            $"stored Metrics is {Py.Repr(stored.Metrics?.Status?.Value)} / {stored.Metrics?.EventThreshold?.Minutes}");
        Ensure(
            stored.ReplicationTime is { } time && time.Status?.Value == "Enabled" && time.Time?.Minutes == 15,
            $"stored ReplicationTime is {Py.Repr(stored.ReplicationTime?.Status?.Value)} / {stored.ReplicationTime?.Time?.Minutes}");
    }

    private static Task Put(IAmazonS3 s3, string source, string roleArn, string dest, int thresholdMinutes) =>
        S3Fidelity.PutReplication(s3, source, roleArn, new ReplicationRule
        {
            Id = "rtc",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter(),
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination
            {
                BucketArn = $"arn:aws:s3:::{dest}",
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

    /// <summary>Call <paramref name="call"/> until a freshly created role stops reading as invalid, bounded by the budget.</summary>
    private static async Task PutWithPropagation(FidelityContext ctx, Func<Task> call)
    {
        var deadline = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 20.0));
        var clock = FidelityTime.StartNew();
        var delay = 1.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        await call();
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes count as gone.</summary>
    private static async Task Teardown(Func<Task> undo, params string[] notFound)
    {
        try
        {
            await undo();
        }
        catch (AmazonS3Exception ex) when (notFound.Contains(ex.ErrorCode))
        {
        }
    }
}
