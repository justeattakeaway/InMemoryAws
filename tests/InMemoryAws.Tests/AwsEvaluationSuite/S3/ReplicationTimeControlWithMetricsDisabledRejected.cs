// Translated from behavioral/s3/check_replication_time_control_with_metrics_disabled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-time-control-with-metrics-disabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTimeControlWithMetricsDisabledRejected
{
    private const string Check = "replication-time-control-with-metrics-disabled-rejected";

    /// <summary>
    /// S3 Replication Time Control cannot run without replication metrics: a rule enabling RTC with
    /// metrics disabled is refused and leaves no configuration, while the same rule with metrics
    /// enabled is stored as written and copies a new object to the destination.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-time-control.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-time-control-with-metrics-disabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check reads the partition off sts:GetCallerIdentity's ARN.
        var partition = ctx.CallerArn.Split(':')[1];

        // The check creates an IAM role S3 (and the account, to probe it) can assume, with an inline
        // policy, only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rtc-role-"));
        var source = await VersionedBucket(ctx, s3, "sim2real-rtc-src-");
        var target = await VersionedBucket(ctx, s3, "sim2real-rtc-dst-");
        // The check then waits until the role can be assumed (sts:AssumeRole) and its grant is honoured;
        // with nothing to propagate, the role is usable at once.
        var destArn = $"arn:{partition}:s3:::{target}";

        var refused = await S3Fidelity.Error(
            () => S3Fidelity.PutReplication(s3, source, roleArn, Rule(destArn, "Disabled")),
            "the call was expected to be refused but it succeeded");
        Ensure(
            (refused.Code, refused.Message) == ("InvalidArgument", "ReplicationTime and ReplicationMetrics should have the same status"),
            $"RTC with metrics disabled answered {S3Fidelity.Repr((refused.Code, refused.Message))}");
        // The .NET SDK answers GetBucketReplication's 404 as an empty success; the refusal is read off the wire.
        var absent = await S3Fidelity.RawError(ctx, "GET", $"{source}?replication");
        Ensure(
            (absent.Code, absent.Message) == ("ReplicationConfigurationNotFoundError", "The replication configuration was not found"),
            $"after the refused put, GetBucketReplication answered {S3Fidelity.Repr((absent.Code, absent.Message))}");

        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(destArn, "Enabled"));
        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        Ensure(stored.Count == 1, $"expected one stored rule, read {stored.Count}");
        var destination = stored[0].Destination;
        Ensure(
            S3Fidelity.RtcTimeIs(destination.ReplicationTime, "Enabled", 15),
            $"stored ReplicationTime is {S3Fidelity.RtcRepr(destination.ReplicationTime)}");
        Ensure(
            S3Fidelity.RtcMetricsIs(destination.Metrics, "Enabled", 15),
            $"stored Metrics is {S3Fidelity.RtcRepr(destination.Metrics)}");

        const string key = "ledger/entry-1.txt";
        var body = Encoding.UTF8.GetBytes($"timed copy for {source}");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, InputStream = new MemoryStream(body) });
        var budget = WaitBudget(ctx, 600.0);
        var origin = await Poll(
            async () => (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value,
            s => s is "COMPLETED" or "FAILED",
            budget,
            "source replication status");
        Ensure(origin == "COMPLETED", $"the source object's ReplicationStatus ended {Py.Repr(origin)}");
        var copy = await Poll(
            () => HeadOrNone(s3, target, key),
            h => h is not null,
            budget,
            "the replica appearing in the destination");
        Ensure(
            copy!.ReplicationStatus?.Value == "REPLICA",
            $"destination object ReplicationStatus is {Py.Repr(copy.ReplicationStatus?.Value)}");
        var copied = await S3Fidelity.GetBytes(s3, target, key);
        Ensure(copied.AsSpan().SequenceEqual(body), $"replica bytes ({copied.Length}) differ from the written ({body.Length})");
    }

    private static ReplicationRule Rule(string destArn, string metricsStatus) => new()
    {
        Id = "timed-copy",
        Status = ReplicationRuleStatus.Enabled,
        Priority = 1,
        Filter = new ReplicationRuleFilter { Prefix = "" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination
        {
            BucketArn = destArn,
            ReplicationTime = S3Fidelity.RtcTime("Enabled", 15),
            Metrics = S3Fidelity.RtcMetrics(metricsStatus, 15),
        },
    };

    /// <summary>Seconds a wait may take: at most <paramref name="cap"/>, never past the check's own budget, floor 5 s.</summary>
    private static double WaitBudget(FidelityContext ctx, double cap) => Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0));

    /// <summary>Call <paramref name="probe"/> until <paramref name="done"/>; fail naming <paramref name="what"/> when the budget runs out.</summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> done, double budgetSeconds, string what)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await probe();
            if (done(last))
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"{what} did not happen within {budgetSeconds:F0}s; last read {Py.Repr(last?.ToString())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task<GetObjectMetadataResponse?> HeadOrNone(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            return await s3.GetObjectMetadataAsync(bucket, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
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
