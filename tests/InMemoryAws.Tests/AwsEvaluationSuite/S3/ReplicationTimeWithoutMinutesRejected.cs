// Translated from behavioral/s3/check_replication_time_without_minutes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-without-minutes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeWithoutMinutesRejected
{
    private const string Check = "replication-time-without-minutes-rejected";
    private const string EmptyTimeMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>
    /// A replication rule whose S3 RTC Time container carries no Minutes is refused as MalformedXML
    /// and leaves the stored rule set as it was; the same rule with 15 minutes is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-time-control.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-without-minutes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtcmin-role-"));
        var dst = await VersionedBucket(ctx, s3, "sim2real-rtcmin-dst-");
        var src = await VersionedBucket(ctx, s3, "sim2real-rtcmin-src-");
        var dstArn = $"arn:aws:s3:::{dst}";

        var good = Rule(dstArn, "rtc-fifteen", 15);
        var deadline = Math.Max(30.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, src, roleArn, good));
            if (error is null)
            {
                break;
            }

            // A role IAM has just created can be unknown to S3 for a few seconds.
            if (error.Code != "InvalidArgument" || clock.Elapsed.TotalSeconds > deadline || attempt == 9)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8)));
        }

        var stored = await ReplicationRules(ctx, s3, src);
        Ensure(stored.Select(r => r.Id).SequenceEqual(["rtc-fifteen"]), $"stored rules [{string.Join(", ", stored.Select(r => Py.Repr(r.Id)))}]");
        var rtc = stored[0].Destination.ReplicationTime;
        Ensure(S3Fidelity.RtcTimeIs(rtc, "Enabled", 15), $"stored ReplicationTime {S3Fidelity.RtcRepr(rtc)}");

        var bad = Rule(dstArn, "rtc-empty", null);
        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, src, roleArn, bad),
            "the request was expected to be refused but succeeded");
        Ensure(refused.Code == "MalformedXML", $"an RTC Time with no Minutes was refused with {Py.Repr(refused.Code)}");
        Ensure(refused.Message == EmptyTimeMessage, $"the refusal said {Py.Repr(refused.Message)}");

        var after = await ReplicationRules(ctx, s3, src);
        Ensure(
            after.Select(r => r.Id).SequenceEqual(["rtc-fifteen"]),
            $"the refused rule set changed the stored rules to [{string.Join(", ", after.Select(r => Py.Repr(r.Id)))}]");
        Ensure(
            S3Fidelity.RtcTimeIs(after[0].Destination.ReplicationTime, "Enabled", 15),
            $"the refused rule set changed ReplicationTime to {S3Fidelity.RtcRepr(after[0].Destination.ReplicationTime)}");
    }

    /// <summary>The rule, with <c>"Time": {"Minutes": minutes}</c>, or <c>"Time": {}</c> for null.</summary>
    private static ReplicationRule Rule(string dstArn, string ruleId, int? minutes) => new()
    {
        Id = ruleId,
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = "rtc/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = dstArn,
            ReplicationTime = S3Fidelity.RtcTime("Enabled", minutes),
            Metrics = S3Fidelity.RtcMetrics("Enabled", 15),
        },
    };

    /// <summary>The stored rules, or none where GetBucketReplication answers ReplicationConfigurationNotFoundError.</summary>
    private static async Task<List<ReplicationRule>> ReplicationRules(FidelityContext ctx, IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.ReplicationOrNone(ctx, s3, bucket))?.Rules ?? [];

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
