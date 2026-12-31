// Translated from behavioral/s3/check_replication_time_without_status_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-without-status-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeWithoutStatusRejected
{
    /// <summary>
    /// A replication rule whose ReplicationTime block omits Status is refused as MalformedXML,
    /// and the stored rule with a complete ReplicationTime stays the bucket's configuration.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketReplication.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-without-status-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check sends the request without Status on a client with parameter validation off; the .NET
        // SDK doesn't validate it, so the same client sends it.
        var raw = ctx.S3;
        var source = await VersionedBucket(ctx, s3, "sim2real-rtcsrc-");
        var target = await VersionedBucket(ctx, s3, "sim2real-rtcdst-");
        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var role = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtcrole-"));

        var complete = S3Fidelity.RtcTime("Enabled", 15);
        var config = Rule("complete", target, complete);
        // A new role can be refused until IAM has propagated it; retry that answer, bounded.
        var deadline = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 120.0));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, role, config));
            if (error is null)
            {
                break;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed.TotalSeconds > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        ctx.OnCleanup(() => Gone(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var rules = await StoredRules(s3, source);
        Ensure(rules.Select(r => r.Id).SequenceEqual(["complete"]), $"stored rules are [{string.Join(", ", rules.Select(r => Py.Repr(r.Id)))}]");
        var storedTime = rules[0].Destination.ReplicationTime;
        Ensure(S3Fidelity.RtcTimeIs(storedTime, "Enabled", 15), $"the stored ReplicationTime is {S3Fidelity.RtcRepr(storedTime)}");

        var broken = Rule("no-status", target, new ReplicationTime { Time = new ReplicationTimeValue { Minutes = 15 } });
        var got = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(raw, source, role, broken),
            "a ReplicationTime without Status was accepted");
        Ensure(
            (got.Code, got.Message) == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a ReplicationTime without Status answered {S3Fidelity.Repr((got.Code, got.Message))}");

        var after = await StoredRules(s3, source);
        Ensure(
            after.Select(r => r.Id).SequenceEqual(["complete"]),
            $"after the refusal the stored rules are [{string.Join(", ", after.Select(r => Py.Repr(r.Id)))}]");
        Ensure(
            S3Fidelity.RtcTimeIs(after[0].Destination.ReplicationTime, "Enabled", 15),
            $"after the refusal the stored ReplicationTime is {S3Fidelity.RtcRepr(after[0].Destination.ReplicationTime)}");
    }

    private static ReplicationRule Rule(string ruleId, string target, ReplicationTime replicationTime) => new()
    {
        Id = ruleId,
        Priority = 1,
        Status = ReplicationRuleStatus.Enabled,
        Filter = new ReplicationRuleFilter { Prefix = $"{ruleId}/" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = $"arn:aws:s3:::{target}",
            ReplicationTime = replicationTime,
            Metrics = S3Fidelity.RtcMetrics("Enabled", 15),
        },
    };

    private static async Task<List<ReplicationRule>> StoredRules(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>A cleanup running <paramref name="undo"/>; only the resource's own not-found codes count as gone.</summary>
    private static async Task Gone(Func<Task> undo, params string[] notFound)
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
