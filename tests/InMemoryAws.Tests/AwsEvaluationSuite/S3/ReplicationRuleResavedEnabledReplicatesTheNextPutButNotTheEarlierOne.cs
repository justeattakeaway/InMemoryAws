// Translated from behavioral/s3/check_replication_rule_resaved_enabled_replicates_the_next_put_but_not_the_earlier_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-rule-resaved-enabled-replicates-the-next-put-but-not-the-earlier-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationRuleResavedEnabledReplicatesTheNextPutButNotTheEarlierOne
{
    private const string Check = "replication-rule-resaved-enabled-replicates-the-next-put-but-not-the-earlier-one";

    /// <summary>
    /// A replication rule re-saved as Enabled replicates the next PUT with no other activation
    /// step, while the object written under the Disabled rule is never copied and gets no status.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-what-is-isnot-replicated.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-rule-resaved-enabled-replicates-the-next-put-but-not-the-earlier-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rpl-role-"));
        var dest = await VersionedBucket(ctx, "sim2real-rpl-dst-");
        var source = await VersionedBucket(ctx, "sim2real-rpl-src-");

        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(dest, ReplicationRuleStatus.Disabled));
        var saved = await StoredStatuses(s3, source);
        Ensure(saved.SequenceEqual(["Disabled"]), $"saved rule statuses [{string.Join(", ", saved.Select(Py.Repr))}]");

        const string earlyBody = "written while the only rule is disabled";
        var early = await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = "early.txt", ContentBody = earlyBody });
        var earlyHead = await s3.GetObjectMetadataAsync(source, "early.txt");
        Ensure(
            earlyHead.ReplicationStatus is null,
            "an object written under a Disabled rule carries ReplicationStatus " +
            Py.Repr(earlyHead.ReplicationStatus?.Value));

        // fixed-wait: IAM exposes no condition that says a new role is usable by S3, and a rule
        // enabled before the role propagates would fail the object it tries to copy.
        await ctx.Delay(TimeSpan.FromSeconds(10));
        await S3Fidelity.PutReplication(s3, source, roleArn, Rule(dest, ReplicationRuleStatus.Enabled));
        saved = await StoredStatuses(s3, source);
        Ensure(saved.SequenceEqual(["Enabled"]), $"re-saved rule statuses [{string.Join(", ", saved.Select(Py.Repr))}]");

        const string lateBody = "written after the rule was re-saved enabled";
        var late = await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = "late.txt", ContentBody = lateBody });
        var (latency, _) = await Poll(
            ctx,
            () => SourceHead(s3, source, "late.txt"),
            h => h.ReplicationStatus?.Value == "COMPLETED",
            240.0);
        using (var replica = await s3.GetObjectAsync(dest, "late.txt"))
        {
            var replicaBytes = Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica));
            Ensure(replicaBytes == lateBody, $"replica holds {Py.Repr(replicaBytes)}, wrote {Py.Repr(lateBody)}");
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"the destination copy reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
            Ensure(replica.VersionId == late.VersionId, "the replica's version id differs from the source version it copies");
        }

        // The earlier object must stay uncopied for a window well past the measured latency.
        var window = TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * latency));
        var clock = FidelityTime.StartNew();
        var seen = new List<string>();
        while (true)
        {
            var got = await HeadOrCode(s3, dest, "early.txt");
            if (got != "404")
            {
                seen.Add(got);
            }

            if (clock.Elapsed >= window)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(seen.Count == 0, $"the object written under the Disabled rule reached the destination: [{string.Join(", ", seen)}]");
        var still = await s3.GetObjectMetadataAsync(source, "early.txt");
        Ensure(
            still.ReplicationStatus is null && still.VersionId == early.VersionId,
            "enabling the rule changed the earlier object: status " +
            $"{Py.Repr(still.ReplicationStatus?.Value)}, same version {(still.VersionId == early.VersionId ? "True" : "False")}");
    }

    private static ReplicationRule Rule(string dest, ReplicationRuleStatus status) => new()
    {
        Id = "all-objects",
        Priority = 1,
        Status = status,
        Filter = new ReplicationRuleFilter { Prefix = "" },
        DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
        Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
    };

    private static async Task<List<string?>> StoredStatuses(IAmazonS3 s3, string bucket) =>
        [.. (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = bucket })).Configuration.Rules.Select(r => (string?)r.Status?.Value)];

    /// <summary><c>_head_or_code(s3, bucket, key)</c>: a description of the HeadObject answer, or its error's HTTP status.</summary>
    private static async Task<string> HeadOrCode(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is not null)
        {
            return ((int)error.StatusCode).ToString(CultureInfo.InvariantCulture);
        }

        var head = await s3.GetObjectMetadataAsync(bucket, key);
        return $"{{'VersionId': {Py.Repr(head.VersionId)}, 'ReplicationStatus': {Py.Repr(head.ReplicationStatus?.Value)}}}";
    }

    /// <summary><c>_source_head(s3, bucket, key)</c>: HeadObject on the source; a FAILED replication ends the wait at once.</summary>
    private static async Task<GetObjectMetadataResponse> SourceHead(IAmazonS3 s3, string bucket, string key)
    {
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        if (head.ReplicationStatus?.Value == "FAILED")
        {
            throw Fail($"replication of {Py.Repr(key)} ended FAILED, expected COMPLETED");
        }

        return head;
    }

    /// <summary><c>_poll(ctx, read, done, cap_s=...)</c>: (seconds, result) once <paramref name="done"/> holds.</summary>
    private static async Task<(double Seconds, T Result)> Poll<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, double capSeconds)
    {
        var budget = Math.Max(5.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 45.0));
        var start = FidelityTime.StartNew();
        while (true)
        {
            var result = await read();
            if (done(result))
            {
                return (start.Elapsed.TotalSeconds, result);
            }

            if (start.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"condition not reached in {budget:F0}s; last read {result}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary><c>_versioned_bucket(ctx, s3, name)</c>: tagged with the check, versioning enabled.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = Check }],
        });
        await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = name,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });
        return name;
    }
}
