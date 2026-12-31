// Translated from behavioral/s3/check_replication_time_enabled_with_metrics_disabled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-enabled-with-metrics-disabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeEnabledWithMetricsDisabledRejected
{
    private const string Check = "replication-time-enabled-with-metrics-disabled-rejected";
    private static readonly (string, string) Mismatch = ("InvalidArgument", "ReplicationTime and ReplicationMetrics should have the same status");

    /// <summary>
    /// Enabling S3 Replication Time Control requires replication metrics enabled too: a rule with
    /// metrics disabled is refused and changes nothing stored, while enabled metrics with Replication
    /// Time Control disabled is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-time-control.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-enabled-with-metrics-disabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var target = await VersionedBucket(ctx, s3, "sim2real-rtcm-dst-");
        var source = await VersionedBucket(ctx, s3, "sim2real-rtcm-src-");
        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtcm-"));

        var got = await Refusal(() => S3Fidelity.PutReplication(s3, source, roleArn, Rule(target, "Enabled", "Disabled")));
        Ensure(got == Mismatch, $"ReplicationTime Enabled with Metrics Disabled was refused with {S3Fidelity.Repr(got)}");
        Ensure(await Statuses(ctx, s3, source) is null, "the refused configuration left a replication rule stored");

        await Accept(ctx, () => S3Fidelity.PutReplication(s3, source, roleArn, Rule(target, "Enabled", "Enabled")));
        var stored = await Converged(ctx, s3, source, ("Enabled", "Enabled"));
        Ensure(stored == ("Enabled", "Enabled"), $"the both-enabled configuration read back as {Repr(stored)}");

        got = await Refusal(() => S3Fidelity.PutReplication(s3, source, roleArn, Rule(target, "Enabled", "Disabled")));
        Ensure(got == Mismatch, $"disabling Metrics under enabled ReplicationTime was refused with {S3Fidelity.Repr(got)}");
        stored = await Statuses(ctx, s3, source);
        Ensure(stored == ("Enabled", "Enabled"), $"after the refused update the rule reads {Repr(stored)}");

        await Accept(ctx, () => S3Fidelity.PutReplication(s3, source, roleArn, Rule(target, "Disabled", "Enabled")));
        stored = await Converged(ctx, s3, source, ("Disabled", "Enabled"));
        Ensure(stored == ("Disabled", "Enabled"), $"Metrics Enabled with ReplicationTime Disabled read back as {Repr(stored)}");
    }

    private static ReplicationRule Rule(string target, string rtc, string metrics) => new()
    {
        Id = "whole-bucket",
        Status = ReplicationRuleStatus.Enabled,
        Priority = 1,
        Filter = new ReplicationRuleFilter { Prefix = "" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{target}",
            ReplicationTime = S3Fidelity.RtcTime(rtc, 15),
            // An event threshold is allowed only alongside an enabled ReplicationTime.
            Metrics = S3Fidelity.RtcMetrics(metrics, rtc == "Enabled" ? 15 : null),
        },
    };

    /// <summary>The (code, message) a refused call carries; an accepted call fails the check.</summary>
    private static async Task<(string?, string?)> Refusal(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the replication configuration was accepted: 200");
        return (error.Code, error.Message);
    }

    /// <summary>(ReplicationTime, Metrics) status of the stored rule, or null when none is stored.</summary>
    private static async Task<(string?, string?)?> Statuses(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        if (await S3Fidelity.ReplicationOrNone(ctx, s3, bucket) is not { } configuration)
        {
            return null;
        }

        var dest = configuration.Rules[0].Destination;
        return (dest.ReplicationTime?.Status?.Value, dest.Metrics?.Status?.Value);
    }

    /// <summary>Put the configuration, retrying only while a just-created role is not yet usable by S3.</summary>
    private static async Task Accept(FidelityContext ctx, Func<Task> put)
    {
        var deadline = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var delay = 2.0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "AccessDenied" || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("the replication configuration was not accepted after 8 attempts");
    }

    private static async Task<(string?, string?)?> Converged(FidelityContext ctx, IAmazonS3 s3, string bucket, (string, string) want)
    {
        var deadline = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await Statuses(ctx, s3, bucket);
            if (seen == want || clock.Elapsed.TotalSeconds > deadline)
            {
                return seen;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static string Repr((string? Time, string? Metrics)? statuses) =>
        statuses is { } s ? $"({Py.Repr(s.Time)}, {Py.Repr(s.Metrics)})" : "None";

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
