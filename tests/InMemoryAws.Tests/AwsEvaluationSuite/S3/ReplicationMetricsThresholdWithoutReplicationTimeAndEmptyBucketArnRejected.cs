// Translated from behavioral/s3/check_replication_metrics_threshold_without_replication_time_and_empty_bucket_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-metrics-threshold-without-replication-time-and-empty-bucket-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationMetricsThresholdWithoutReplicationTimeAndEmptyBucketArnRejected
{
    private const string Check = "replication-metrics-threshold-without-replication-time-and-empty-bucket-arn-rejected";

    private static readonly (string? Code, string? Message) NotFound = ("ReplicationConfigurationNotFoundError", "The replication configuration was not found");

    /// <summary>
    /// PutBucketReplication refuses Metrics with an EventThreshold but no ReplicationTime, and a
    /// destination Bucket ARN naming no bucket, storing nothing; Metrics beside ReplicationTime and
    /// the destination bucket's own ARN are accepted and read back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-time-control.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Destination.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-metrics-threshold-without-replication-time-and-empty-bucket-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rmet-src-", Check);
        var target = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rmet-dst-", Check);

        // The check creates an IAM role S3 can assume, allowed to read the source and write replicas
        // into the target; the cloud checks no role it doesn't have, so the role is a stand-in named here only.
        var role = FidelityContext.UniqueName("sim2real-rmet-");
        var roleArn = ctx.RoleArn(role);
        Ensure(roleArn == $"arn:aws:iam::{ctx.Account}:role/{role}", $"CreateRole returned the ARN {Py.Repr(roleArn)}");
        var targetArn = $"arn:aws:s3:::{target}";
        static Metrics NewMetrics() => new() { Status = MetricsStatus.Enabled, EventThreshold = new ReplicationTimeValue { Minutes = 15 } };

        Task Put(ReplicationDestination destination) => S3Fidelity.PutReplication(s3, source, roleArn, Rule(destination));

        // The legal neighbour: the same Metrics beside an enabled ReplicationTime, on the real bucket.
        var legal = new ReplicationDestination
        {
            BucketArn = targetArn,
            Metrics = NewMetrics(),
            ReplicationTime = new ReplicationTime { Status = ReplicationTimeStatus.Enabled, Time = new ReplicationTimeValue { Minutes = 15 } },
        };
        await ReplicationRefusals.UntilAccepted(ctx, () => Put(legal));
        ctx.OnCleanup(() => ReplicationRefusals.Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(rules.Count == 1, $"expected the one rule stored, read back {rules.Count}");
        var stored = rules[0].Destination;
        Ensure(stored.BucketArn == targetArn, "the stored destination is not the target bucket's ARN");
        Ensure(S3Fidelity.RtcMetricsIs(stored.Metrics, "Enabled", 15), $"the stored Metrics were {S3Fidelity.RtcRepr(stored.Metrics)}");
        Ensure(S3Fidelity.RtcTimeIs(stored.ReplicationTime, "Enabled", 15), $"the stored ReplicationTime was {S3Fidelity.RtcRepr(stored.ReplicationTime)}");

        await s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source });
        var gone = await ReplicationRefusals.UntilGone(ctx, source);
        Ensure(gone == NotFound, $"after DeleteBucketReplication the read answered {S3Fidelity.Repr(gone)}");

        var got = await ReplicationRefusals.Refused(() => Put(new ReplicationDestination { BucketArn = targetArn, Metrics = NewMetrics() }));
        Ensure(
            got == ("InvalidArgument", "Metrics cannot contain an event threshold when ReplicationTime is not specified or Disabled"),
            $"Metrics with an EventThreshold and no ReplicationTime answered {S3Fidelity.Repr(got)}");
        var after = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(after == NotFound, $"after the Metrics refusal the read answered {S3Fidelity.Repr(after)}");

        got = await ReplicationRefusals.Refused(() => Put(new ReplicationDestination { BucketArn = "arn:aws:s3:::" }));
        Ensure(got == ("InvalidArgument", "Failed to parse bucket ARN"), $"a destination Bucket of 'arn:aws:s3:::' answered {S3Fidelity.Repr(got)}");
        after = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(after == NotFound, $"after the empty bucket ARN refusal the read answered {S3Fidelity.Repr(after)}");
    }

    /// <summary><c>_rule(destination)</c>.</summary>
    private static ReplicationRule Rule(ReplicationDestination destination)
    {
        var rule = S3Fidelity.Rule("metered", 1, "logs/", destination.BucketArn);
        rule.Destination = destination;
        return rule;
    }
}
