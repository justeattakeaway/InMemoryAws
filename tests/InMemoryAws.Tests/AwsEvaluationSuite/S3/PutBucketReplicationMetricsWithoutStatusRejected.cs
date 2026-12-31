// Translated from behavioral/s3/check_put_bucket_replication_metrics_without_status_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-replication-metrics-without-status-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketReplicationMetricsWithoutStatusRejected
{
    /// <summary>
    /// PutBucketReplication refuses a rule whose Destination Metrics carries no Status as
    /// MalformedXML and keeps the stored configuration; the same rule with Status is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Metrics.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-replication-metrics-without-status-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check turns botocore's parameter validation off so the request without Status reaches S3;
        // the .NET SDK doesn't validate it, so the one client serves both.
        var raw = s3;
        var source = await VersionedBucket(ctx, "sim2real-replsrc-");
        var target = await VersionedBucket(ctx, "sim2real-repldst-");

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var role = ctx.RoleArn(FidelityContext.UniqueName("sim2real-replrole-"));

        await s3.PutBucketReplicationAsync(Config(source, role, target, "with-status", MetricsStatus.Enabled));

        var error = await S3Fidelity.Error(
            () => raw.PutBucketReplicationAsync(Config(source, role, target, "no-status", null)),
            "the call was expected to be refused but returned a success");
        var got = (error.Code, error.Message);
        var want = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");
        Ensure(got == want, $"Metrics without Status answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        var kept = await Stored(ctx, s3, source, [("with-status", "Enabled")]);
        Ensure(
            kept.SequenceEqual([("with-status", "Enabled")]),
            $"after the refused put the stored rules are {Py.Repr(kept)}, expected the with-status rule");

        // The identical rule with its Status restored is accepted and replaces the stored one.
        await s3.PutBucketReplicationAsync(Config(source, role, target, "no-status", MetricsStatus.Enabled));
        var now = await Stored(ctx, s3, source, [("no-status", "Enabled")]);
        Ensure(
            now.SequenceEqual([("no-status", "Enabled")]),
            $"with Status restored the stored rules are {Py.Repr(now)}, expected the no-status rule");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.PutVersioning(ctx.S3, name, "Enabled");
        return name;
    }

    /// <summary>The stored (rule id, metrics status) pairs, polled until they equal <paramref name="want"/> or time is up.</summary>
    private static async Task<List<(string? Id, string? Status)>> Stored(
        FidelityContext ctx, IAmazonS3 s3, string bucket, List<(string? Id, string? Status)> want)
    {
        var left = ctx.TimeLeftSeconds;
        var limit = TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(30.0, left / 3)));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;
            var seen = rules.Select(r => ((string?)r.Id, (string?)r.Destination.Metrics?.Status?.Value)).ToList();
            if (seen.SequenceEqual(want) || clock.Elapsed > limit)
            {
                return seen;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static PutBucketReplicationRequest Config(string source, string role, string target, string ruleId, MetricsStatus? metricsStatus) => new()
    {
        BucketName = source,
        Configuration = new ReplicationConfiguration
        {
            Role = role,
            Rules =
            [
                new ReplicationRule
                {
                    Id = ruleId,
                    Priority = 1,
                    Status = ReplicationRuleStatus.Enabled,
                    Filter = new ReplicationRuleFilter { Prefix = "orders/" },
                    DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                    Destination = new ReplicationDestination
                    {
                        BucketArn = $"arn:aws:s3:::{target}",
                        Metrics = new Metrics { Status = metricsStatus, EventThreshold = new ReplicationTimeValue { Minutes = 15 } },
                        ReplicationTime = new ReplicationTime
                        {
                            Status = ReplicationTimeStatus.Enabled,
                            Time = new ReplicationTimeValue { Minutes = 15 },
                        },
                    },
                },
            ],
        },
    };
}
