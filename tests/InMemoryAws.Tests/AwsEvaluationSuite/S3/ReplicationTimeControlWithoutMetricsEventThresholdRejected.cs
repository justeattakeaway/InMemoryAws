// Translated from behavioral/s3/check_replication_time_control_without_metrics_event_threshold_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-control-without-metrics-event-threshold-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeControlWithoutMetricsEventThresholdRejected
{
    private const string Check = "replication-time-control-without-metrics-event-threshold-rejected";

    /// <summary>
    /// A rule with S3 Replication Time Control whose Metrics lacks an EventThreshold is refused and
    /// stores nothing; the same rule with EventThreshold of 15 minutes is accepted and reads back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-control-without-metrics-event-threshold-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var src = await VersionedBucket(ctx, s3, "sim2real-rtc-src-");
        var dst = await VersionedBucket(ctx, s3, "sim2real-rtc-dst-");
        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtc-role-"));

        Task Put(Metrics metrics) => S3Fidelity.PutReplication(s3, src, roleArn, Rule(dst, metrics));

        var got = await S3Fidelity.Error(
            () => Put(S3Fidelity.RtcMetrics("Enabled", null)),
            "the call was expected to be refused but it succeeded");
        Ensure(
            (got.Code, got.Message) == ("InvalidArgument", "ReplicationMetrics must contain an event threshold"),
            $"Metrics without EventThreshold beside ReplicationTime answered {S3Fidelity.Repr((got.Code, got.Message))}");

        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{src}?replication");
        Ensure(
            (absent.Code, absent.Message) == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr((absent.Code, absent.Message))}; no rule should be stored");

        await AcceptWhenRoleVisible(ctx, () => Put(S3Fidelity.RtcMetrics("Enabled", 15)));
        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = src }), "NoSuchBucket"));

        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = src })).Configuration;
        Ensure(stored.Role == roleArn, "the stored Role is not the role the rule was put with");
        var rules = stored.Rules;
        Ensure(rules.Count == 1, $"expected one stored rule, got {rules.Count}");
        var dest = rules[0].Destination;
        Ensure(dest.BucketArn == $"arn:aws:s3:::{dst}", $"stored destination {Py.Repr(dest.BucketArn)}");
        Ensure(
            S3Fidelity.RtcMetricsIs(dest.Metrics, "Enabled", 15),
            $"stored Metrics {S3Fidelity.RtcRepr(dest.Metrics)}; expected Enabled with a 15-minute threshold");
        Ensure(
            S3Fidelity.RtcTimeIs(dest.ReplicationTime, "Enabled", 15),
            $"stored ReplicationTime {S3Fidelity.RtcRepr(dest.ReplicationTime)}");
    }

    private static ReplicationRule Rule(string dst, Metrics metrics) => new()
    {
        Id = "rtc",
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = "" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{dst}",
            ReplicationTime = S3Fidelity.RtcTime("Enabled", 15),
            Metrics = metrics,
        },
    };

    /// <summary>Run <paramref name="call"/>; a just-created role may not be visible yet, so retry a bounded few times.</summary>
    private static async Task AcceptWhenRoleVisible(FidelityContext ctx, Func<Task> call)
    {
        var deadline = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (error.Code is not ("InvalidArgument" or "AccessDenied") || !(error.Message ?? "").Contains("role", StringComparison.OrdinalIgnoreCase))
            {
                throw error.Exception;
            }

            if (attempt == 7 || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 8.0)));
        }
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
