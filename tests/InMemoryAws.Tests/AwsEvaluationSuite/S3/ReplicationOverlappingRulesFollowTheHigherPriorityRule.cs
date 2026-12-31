// Translated from behavioral/s3/check_replication_overlapping_rules_follow_the_higher_priority_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-overlapping-rules-follow-the-higher-priority-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationOverlappingRulesFollowTheHigherPriorityRule
{
    /// <summary>
    /// When several replication rules to one destination match an object, S3 replicates it by the
    /// rule with the highest Priority number, whatever the rules' order or prefix lengths; an object
    /// only the lowest rule matches follows that rule.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_ReplicationRule.html
    /// Reference: https://docs.aws.amazon.com/help-panel/AmazonS3/latest/console/hp-replication-edit-priority-page.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-overlapping-rules-follow-the-higher-priority-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-prio-"));
        var dest = await VersionedBucket(ctx, s3, "sim2real-prio-dst-");
        var source = await VersionedBucket(ctx, s3, "sim2real-prio-src-");

        ReplicationRule Rule(string ruleId, int priority, string prefix, string storageClass) => new()
        {
            Id = ruleId,
            Priority = priority,
            Status = ReplicationRuleStatus.Enabled,
            Filter = new ReplicationRuleFilter { Prefix = prefix },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}", StorageClass = new S3StorageClass(storageClass) },
        };

        await PutReplication(ctx, () => S3Fidelity.PutReplication(
            s3,
            source,
            roleArn,
            Rule("broad-low", 1, "shared/", "STANDARD_IA"),
            Rule("middle-high", 5, "shared/hot/", "ONEZONE_IA"),
            Rule("narrow-mid", 3, "shared/hot/x", "INTELLIGENT_TIERING")));
        ctx.OnCleanup(() => Teardown(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }), "NoSuchBucket"));
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var got = "[" + string.Join(", ", stored.Select(r => (r.Id, r.Priority)).Order().Select(r => $"({Py.Repr(r.Id)}, {r.Priority})")) + "]";
        Ensure(
            got == "[('broad-low', 1), ('middle-high', 5), ('narrow-mid', 3)]",
            $"stored rules are {got}");

        // Matched by all three rules: neither the first- or last-listed nor the longest-prefix rule.
        const string every = "shared/hot/x-all.txt", lowOnly = "shared/low-only.txt", neither = "elsewhere/none.txt";
        foreach (var key in new[] { every, lowOnly, neither })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = key, ContentBody = $"payload of {key}" });
        }

        var untouched = await s3.GetObjectMetadataAsync(source, neither);
        Ensure(
            untouched.ReplicationStatus is null,
            "an object no rule matches carries ReplicationStatus " +
            $"{Py.Repr(untouched.ReplicationStatus?.Value)}; expected none");

        var high = await ReplicaStorageClass(ctx, s3, dest, every);
        Ensure(
            high == "ONEZONE_IA",
            $"the object all three rules match was replicated as {Py.Repr(high)}; the priority-5 rule says " +
            "'ONEZONE_IA', the priority-3 rule 'INTELLIGENT_TIERING' and the priority-1 rule " +
            "'STANDARD_IA'");
        var low = await ReplicaStorageClass(ctx, s3, dest, lowOnly);
        Ensure(
            low == "STANDARD_IA",
            $"the object only the priority-1 rule matches was replicated as {Py.Repr(low)}, not 'STANDARD_IA'");

        using (var replica = await s3.GetObjectAsync(dest, every))
        {
            var body = System.Text.Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica));
            Ensure(body == $"payload of {every}", $"replica body is {Py.Repr(body)}");
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"the destination copy reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
        }

        Ensure(
            (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = dest, Prefix = "elsewhere/" })).KeyCount == 0,
            "an object no rule matches appeared in the destination bucket");
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new Tag { Key = "sim2real", Value = "replication-priority" }],
        });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>PutBucketReplication, retried while a brand-new role is not yet accepted.</summary>
    private static async Task PutReplication(FidelityContext ctx, Func<Task> put)
    {
        var delay = 2.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            // A role IAM created moments ago can be refused until it propagates.
            if (error.Code != "InvalidRequest" || ctx.TimeLeftSeconds < 60)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("PutBucketReplication never accepted the replication role");
    }

    /// <summary>Poll the destination until the replica of <paramref name="key"/> exists; return its storage class.</summary>
    private static async Task<string> ReplicaStorageClass(FidelityContext ctx, IAmazonS3 s3, string dest, string key)
    {
        var deadline = TimeSpan.FromSeconds(Math.Max(30.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(dest, key));
            if (head is not null)
            {
                return head.StorageClass?.Value ?? "STANDARD";
            }

            if (error!.StatusCode != System.Net.HttpStatusCode.NotFound)
            {
                throw error.Exception;
            }

            if (clock.Elapsed > deadline)
            {
                throw Fail($"no replica of {Py.Repr(key)} reached the destination bucket");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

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
