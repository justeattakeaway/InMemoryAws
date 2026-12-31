// Translated from behavioral/s3/check_replication_rtc_empty_duration_containers_rejected_as_malformed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rtc-empty-duration-containers-rejected-as-malformed</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRtcEmptyDurationContainersRejectedAsMalformed
{
    private const string Check = "replication-rtc-empty-duration-containers-rejected-as-malformed";
    private const int Fifteen = 15;

    private static readonly (string?, string?) Malformed = (
        "MalformedXML",
        "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// PutBucketReplication refuses an S3 RTC Time or metrics EventThreshold sent as an empty element
    /// as malformed XML, though Minutes is optional in the model; the stored rule is left unchanged.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationTimeValue.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rtc-empty-duration-containers-rejected-as-malformed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtce-"));
        var dst = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rtce-b-", Check);
        var src = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rtce-a-", Check);

        var emptyTime = LegalRule(dst);
        emptyTime.Destination.ReplicationTime.Time = new ReplicationTimeValue();
        var noTime = await ReplicationRefusals.Refused(() => S3Fidelity.PutReplication(s3, src, roleArn, emptyTime));
        Ensure(noTime == Malformed, $"an empty ReplicationTime Time element answered {S3Fidelity.Repr(noTime)}");
        var nothing = await ReplicationReadBack.GetRefusal(ctx, src);
        Ensure(
            nothing == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put the bucket's replication read answered {S3Fidelity.Repr(nothing)}");

        await S3Fidelity.PutReplication(s3, src, roleArn, LegalRule(dst));
        var before = await S3RtcDurations.StoredRules(ctx, s3, src);
        var dest = before[0].Destination;
        Ensure(
            S3Fidelity.RtcTimeIs(dest.ReplicationTime, "Enabled", Fifteen) && S3Fidelity.RtcMetricsIs(dest.Metrics, "Enabled", Fifteen),
            $"the accepted rule's destination reads back as {ReplicationReadBack.DestinationRepr(dest)}");

        var emptyThreshold = LegalRule(dst);
        emptyThreshold.Destination.Metrics.EventThreshold = new ReplicationTimeValue();
        var noThreshold = await ReplicationRefusals.Refused(() => S3Fidelity.PutReplication(s3, src, roleArn, emptyThreshold));
        Ensure(noThreshold == Malformed, $"an empty Metrics EventThreshold element answered {S3Fidelity.Repr(noThreshold)}");
        var after = await ReplicationReadBack.Rules(ctx, s3, src);
        Ensure(
            ReplicationReadBack.RulesRepr(after) == ReplicationReadBack.RulesRepr(before),
            $"the refused put changed the stored rules from {ReplicationReadBack.RulesRepr(before)} to {ReplicationReadBack.RulesRepr(after)}");
    }

    /// <summary>A replication rule with RTC and metrics both set to the only accepted 15 minutes.</summary>
    private static ReplicationRule LegalRule(string destination) => new()
    {
        Id = "timed",
        Status = ReplicationRuleStatus.Enabled,
        Priority = 3,
        Filter = new ReplicationRuleFilter { Prefix = "timed/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{destination}",
            ReplicationTime = S3Fidelity.RtcTime("Enabled", Fifteen),
            Metrics = S3Fidelity.RtcMetrics("Enabled", Fifteen),
        },
    };
}
