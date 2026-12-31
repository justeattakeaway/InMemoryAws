// Translated from behavioral/s3/check_replication_rule_copies_only_writes_made_after_it_is_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-copies-only-writes-made-after-it-is-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleCopiesOnlyWritesMadeAfterItIsEnabled
{
    private const string Check = "replication-rule-copies-only-writes-made-after-it-is-enabled";

    /// <summary>
    /// A replication rule copies nothing while Disabled and starts copying the moment it is saved
    /// Enabled: the next write reaches the destination, and the object written while the rule was
    /// disabled is never marked for replication nor copied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-copies-only-writes-made-after-it-is-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string partition = "aws";

        // The check creates an IAM role S3 can assume (and waits until it can be assumed) only to name
        // it on the configuration; the cloud checks no role it doesn't have, so the role is always usable.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rlon-role-"));
        var source = await VersionedBucket(ctx, "sim2real-rlon-src-");
        var target = await VersionedBucket(ctx, "sim2real-rlon-dst-");
        var destArn = $"arn:{partition}:s3:::{target}";

        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(destArn, ReplicationRuleStatus.Disabled));
        var saved = await StoredRules(s3, source);
        Ensure(
            saved.Select(r => r.Status?.Value).SequenceEqual(["Disabled"]),
            $"stored rules read back as {Describe(saved)}");

        const string dormantKey = "batch/written-while-disabled.txt";
        const string dormantBody = "written while the rule was disabled";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = dormantKey, ContentBody = dormantBody });
        var dormantHead = await s3.GetObjectMetadataAsync(source, dormantKey);
        Ensure(
            dormantHead.ReplicationStatus is null,
            $"a write under a disabled rule was marked {Py.Repr(dormantHead.ReplicationStatus?.Value)}");

        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(destArn, ReplicationRuleStatus.Enabled));
        saved = await StoredRules(s3, source);
        Ensure(
            saved.Select(r => r.Status?.Value).SequenceEqual(["Enabled"]),
            $"stored rules read back as {Describe(saved)}");

        const string liveKey = "batch/written-after-enable.txt";
        var liveBody = $"written after enabling the rule on {source}";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = liveKey, ContentBody = liveBody });
        var budget = WaitBudget(ctx, 600.0);
        var started = FidelityTime.StartNew();
        var copy = await Poll(
            () => HeadOrNull(s3, target, liveKey),
            h => h is not null,
            budget,
            "the post-enable write appearing in the destination",
            h => h is null ? "None" : "{...}");
        var latency = started.Elapsed.TotalSeconds;
        Ensure(
            copy!.ReplicationStatus?.Value == "REPLICA",
            $"destination object ReplicationStatus is {Py.Repr(copy.ReplicationStatus?.Value)}");
        var copied = Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, target, liveKey));
        Ensure(copied == liveBody, $"replica bytes {Py.Repr(copied)} differ from the written {Py.Repr(liveBody)}");
        var origin = await Poll(
            async () => (await s3.GetObjectMetadataAsync(source, liveKey)).ReplicationStatus?.Value,
            s => s is "COMPLETED" or "FAILED",
            budget,
            "source replication status",
            Py.Repr);
        Ensure(origin == "COMPLETED", $"the post-enable write's ReplicationStatus ended {Py.Repr(origin)}");

        // The dormant object must stay unreplicated for well past the time the live copy took.
        var window = TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * latency));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var late = await HeadOrNull(s3, target, dormantKey);
            Ensure(late is null, $"the object written while disabled was copied: {Py.Repr(late?.ReplicationStatus?.Value)}");
            if (clock.Elapsed >= window)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }

        dormantHead = await s3.GetObjectMetadataAsync(source, dormantKey);
        Ensure(
            dormantHead.ReplicationStatus is null,
            $"enabling the rule marked the earlier write {Py.Repr(dormantHead.ReplicationStatus?.Value)}");
        var listed = (await S3CoreFidelity.ListAllKeys(s3, target)).Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual([liveKey]),
            $"destination holds [{string.Join(", ", listed.Select(Py.Repr))}], expected only the post-enable write");
    }

    private static ReplicationRule Rule(string destArn, ReplicationRuleStatus status) => new()
    {
        Id = "copy-all",
        Status = status,
        Priority = 1,
        Filter = new ReplicationRuleFilter { Prefix = "" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = destArn },
    };

    private static async Task<List<ReplicationRule>> StoredRules(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules;

    private static string Describe(IEnumerable<ReplicationRule> rules) =>
        "[" + string.Join(", ", rules.Select(r => $"{{'ID': {Py.Repr(r.Id)}, 'Status': {Py.Repr(r.Status?.Value)}}}")) + "]";

    /// <summary><c>_wait_budget(ctx, cap)</c>: at most <paramref name="cap"/>, never past the budget, floor 5 s.</summary>
    private static TimeSpan WaitBudget(FidelityContext ctx, double cap) =>
        TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 45.0)));

    /// <summary><c>_poll(probe, done, budget_s, what)</c>, polling every 2 s.</summary>
    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> done, TimeSpan budget, string what, Func<T, string> repr) =>
        await S3Fidelity.PollUntil(
            probe,
            done,
            budget,
            TimeSpan.FromSeconds(2),
            last => $"{what} did not happen within {budget.TotalSeconds:F0}s; last read {repr(last)}");

    /// <summary><c>_head_status(s3, bucket, key)</c>: HeadObject, or null on a 404.</summary>
    private static async Task<GetObjectMetadataResponse?> HeadOrNull(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            return await s3.GetObjectMetadataAsync(bucket, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary><c>_versioned_bucket(ctx, s3, name)</c>: a tagged, versioning-enabled bucket, purged at cleanup.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
