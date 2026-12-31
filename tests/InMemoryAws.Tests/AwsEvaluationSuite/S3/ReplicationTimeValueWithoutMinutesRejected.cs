// Translated from behavioral/s3/check_replication_time_value_without_minutes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-value-without-minutes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeValueWithoutMinutesRejected
{
    private const string Check = "replication-time-value-without-minutes-rejected";
    private const int RtcMinutes = 15;
    private const string SentTime = "<Time><Minutes>15</Minutes></Time>";
    private const string EmptyTime = "<Time><Minutes></Minutes></Time>";
    private static readonly (string?, string?) Refusal = ("InvalidArgument", "Invalid time minute value");

    /// <summary>
    /// PutBucketReplication refuses an S3 RTC Time whose Minutes element holds no value, storing
    /// nothing on a fresh bucket and leaving a stored rule unchanged; Minutes 15 is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-value-without-minutes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rtv-src-", Check);
        var target = await ReplicationRefusals.NewVersionedBucket(ctx, s3, "sim2real-rtv-dst-", Check);

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtv-"));

        // The SDK only serialises integers, so this client empties the Minutes element before signing.
        var emptying = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is PutBucketReplicationRequest)
            {
                var sent = Encoding.UTF8.GetString(S3Fidelity.RequestBody(request));
                Ensure(sent.Split(SentTime).Length == 2, $"the serialised body has no single {Py.Repr(SentTime)}");
                S3Fidelity.ReplaceInRequestBody(request, SentTime, EmptyTime);
            }
        });

        var got = await ReplicationRefusals.Refused(() => S3Fidelity.PutReplication(emptying, source, roleArn, RtcRule(target)));
        Ensure(got == Refusal, $"an empty RTC Minutes on a fresh bucket answered {S3Fidelity.Repr(got)}");
        var absent = await ReplicationReadBack.GetRefusal(ctx, source);
        Ensure(
            absent == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put GetBucketReplication answered {S3Fidelity.Repr(absent)}");

        await S3Fidelity.PutReplication(s3, source, roleArn, RtcRule(target));
        var stored = await S3RtcDurations.StoredRules(ctx, s3, source);
        Ensure(stored.Select(r => r.Id).SequenceEqual(["rtc"]), $"the accepted put stored rules {ReplicationReadBack.RulesRepr(stored)}");
        var rtc = stored[0].Destination.ReplicationTime;
        Ensure(S3Fidelity.RtcTimeIs(rtc, "Enabled", RtcMinutes), $"the accepted RTC rule reads back as {S3Fidelity.RtcRepr(rtc)}");

        got = await ReplicationRefusals.Refused(() => S3Fidelity.PutReplication(emptying, source, roleArn, RtcRule(target)));
        Ensure(got == Refusal, $"an empty RTC Minutes over a stored rule answered {S3Fidelity.Repr(got)}");
        var kept = await ReplicationReadBack.Rules(ctx, s3, source);
        Ensure(
            ReplicationReadBack.RulesRepr(kept) == ReplicationReadBack.RulesRepr(stored),
            $"the refused put changed the stored rules from {ReplicationReadBack.RulesRepr(stored)} to {ReplicationReadBack.RulesRepr(kept)}");
    }

    /// <summary>One enabled rule replicating everything with RTC on and its required metrics.</summary>
    private static ReplicationRule RtcRule(string target) => new()
    {
        Id = "rtc",
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter(),
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{target}",
            Metrics = S3Fidelity.RtcMetrics("Enabled", RtcMinutes),
            ReplicationTime = S3Fidelity.RtcTime("Enabled", RtcMinutes),
        },
    };
}
