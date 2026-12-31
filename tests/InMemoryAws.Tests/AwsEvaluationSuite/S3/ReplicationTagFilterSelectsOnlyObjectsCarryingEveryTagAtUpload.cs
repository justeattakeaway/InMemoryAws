// Translated from behavioral/s3/check_replication_tag_filter_selects_only_objects_carrying_every_tag_at_upload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-tag-filter-selects-only-objects-carrying-every-tag-at-upload</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationTagFilterSelectsOnlyObjectsCarryingEveryTagAtUpload
{
    private const string Check = "replication-tag-filter-selects-only-objects-carrying-every-tag-at-upload";

    private static readonly (string Key, string Value)[] RuleTags = [("class", "finance"), ("stage", "final")];

    /// <summary>
    /// A replication filter of two tags copies only objects uploaded carrying both (extra tags
    /// allowed), with their tags; one matching tag, or both added after the upload, copies nothing.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-tag-filter-selects-only-objects-carrying-every-tag-at-upload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-repl-role-"));
        var dest = await NewBucket(ctx, "sim2real-repltag-dst-");
        var source = await NewBucket(ctx, "sim2real-repltag-src-");
        List<Tag> TagList() => [.. RuleTags.Select(t => new Tag { Key = t.Key, Value = t.Value })];
        var rule = new ReplicationRule
        {
            Id = "both-tags",
            Status = ReplicationRuleStatus.Enabled,
            Priority = 1,
            Filter = new ReplicationRuleFilter { And = new ReplicationRuleAndOperator { Tags = TagList() } },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        };
        await ApplyReplication(ctx, s3, source, roleArn, rule);
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var storedTags = Pairs(stored[0].Filter?.And?.Tags ?? []);
        Ensure(
            stored.Count == 1 && storedTags.SequenceEqual(RuleTags),
            $"GetBucketReplication returned filters with tags [{string.Join(", ", storedTags.Select(Repr))}]");

        // fixed-wait: a new role's inline policy takes effect for S3's replication with no signal to poll
        await ctx.Delay(TimeSpan.FromSeconds(10.0));
        var uploads = new Dictionary<string, string>
        {
            ["reports/one-tag.txt"] = "class=finance",
            ["reports/both-tags.txt"] = "class=finance&stage=final",
            ["reports/extra-tag.txt"] = "class=finance&owner=ops&stage=final",
        };
        foreach (var (key, tagging) in uploads)
        {
            await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = source,
                Key = key,
                ContentBody = $"payload for {key}",
                TagSet = ParseTagging(tagging),
            });
        }

        const string late = "reports/tagged-later.txt";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = late, ContentBody = "tagged after the upload" });
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = source, Key = late, Tagging = new Tagging { TagSet = TagList() } });
        var lateTags = Pairs((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = source, Key = late })).Tagging);
        Ensure(
            lateTags.SequenceEqual(RuleTags),
            $"the later tagging of {Py.Repr(late)} stored [{string.Join(", ", lateTags.Select(Repr))}]");

        // Written after the late tagging, so its replica landing bounds any copy of the late object.
        const string closing = "reports/written-last.txt";
        uploads[closing] = "class=finance&stage=final";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = source,
            Key = closing,
            ContentBody = $"payload for {closing}",
            TagSet = ParseTagging(uploads[closing]),
        });
        string[] selected = ["reports/both-tags.txt", "reports/extra-tag.txt", closing];
        await WaitReplicated(ctx, s3, source, dest, selected);
        foreach (var key in selected)
        {
            using (var replica = await s3.GetObjectAsync(dest, key))
            {
                Ensure(
                    replica.ReplicationStatus?.Value == "REPLICA",
                    $"the destination copy of {Py.Repr(key)} reports ReplicationStatus " +
                    $"{Py.Repr(replica.ReplicationStatus?.Value)}, expected 'REPLICA'");
                Ensure(
                    Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica)) == $"payload for {key}",
                    $"the replica of {Py.Repr(key)} has other bytes");
            }

            var want = Pairs(ParseTagging(uploads[key]));
            var got = Pairs((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = dest, Key = key })).Tagging);
            Ensure(
                got.SequenceEqual(want),
                $"the replica of {Py.Repr(key)} carries tags [{string.Join(", ", got.Select(Repr))}], expected [{string.Join(", ", want.Select(Repr))}]");
        }

        foreach (var key in new[] { "reports/one-tag.txt", late })
        {
            var status = await Status(s3, source, key);
            Ensure(
                status is null,
                $"{Py.Repr(key)} was not uploaded with both rule tags, yet reports ReplicationStatus {Py.Repr(status)}");
            Ensure(await Missing(s3, dest, key), $"{Py.Repr(key)} was copied although the rule does not select it");
        }

        var listed = (await S3CoreFidelity.ListAllKeys(s3, dest)).Order(StringComparer.Ordinal).ToList();
        var expected = selected.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(expected),
            $"the destination lists [{string.Join(", ", listed.Select(Py.Repr))}]; expected exactly the selected keys " +
            $"[{string.Join(", ", selected.Select(Py.Repr))}]");
    }

    private static List<Tag> ParseTagging(string tagging) =>
        [.. tagging.Split('&').Select(pair => pair.Split('=')).Select(kv => new Tag { Key = kv[0], Value = kv[1] })];

    private static List<(string Key, string Value)> Pairs(IEnumerable<Tag> tags) =>
        [.. tags.Select(t => (t.Key, t.Value)).Order()];

    private static string Repr((string Key, string Value) pair) => $"({Py.Repr(pair.Key)}, {Py.Repr(pair.Value)})";

    /// <summary><c>_remaining(ctx, reserve_s, floor_s)</c>.</summary>
    private static TimeSpan Remaining(FidelityContext ctx, double reserveSeconds, double floorSeconds = 20.0) =>
        TimeSpan.FromSeconds(Math.Max(floorSeconds, ctx.TimeLeftSeconds - reserveSeconds));

    /// <summary><c>_status(s3, bucket, key)</c>: the ReplicationStatus HeadObject reports (null when S3 sets none).</summary>
    private static async Task<string?> Status(IAmazonS3 s3, string bucket, string key) =>
        (await s3.GetObjectMetadataAsync(bucket, key)).ReplicationStatus?.Value;

    /// <summary><c>_missing(s3, bucket, key)</c>: true when HeadObject answers 404.</summary>
    private static async Task<bool> Missing(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            await s3.GetObjectMetadataAsync(bucket, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return true;
        }

        return false;
    }

    /// <summary><c>_wait_replicated(ctx, s3, source, dest, keys)</c>: every key COMPLETED at the source and present in the destination.</summary>
    private static async Task WaitReplicated(FidelityContext ctx, IAmazonS3 s3, string source, string dest, IReadOnlyList<string> keys)
    {
        var deadline = Remaining(ctx, 90.0);
        var clock = FidelityTime.StartNew();
        var pending = keys.ToList();
        var seen = new Dictionary<string, string?>();
        while (pending.Count > 0)
        {
            foreach (var key in pending.ToList())
            {
                seen[key] = await Status(s3, source, key);
                if (seen[key] == "COMPLETED" && !await Missing(s3, dest, key))
                {
                    pending.Remove(key);
                }
            }

            if (pending.Count == 0)
            {
                return;
            }

            if (clock.Elapsed > deadline)
            {
                throw Fail(
                    $"{pending.Count} selected object(s) never finished replicating; last source " +
                    $"statuses [{string.Join(", ", pending.Select(k => $"({Py.Repr(k)}, {Py.Repr(seen[k])})"))}]");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    /// <summary><c>_apply_replication(ctx, s3, source, config)</c>: retried while a just-created role is not yet accepted.</summary>
    private static async Task ApplyReplication(FidelityContext ctx, IAmazonS3 s3, string source, string roleArn, ReplicationRule rule)
    {
        var deadline = Remaining(ctx, 200.0);
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, rule));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || attempt == 9 || clock.Elapsed > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }
    }

    /// <summary><c>_new_bucket(ctx, s3, name)</c>: a versioned, tagged bucket whose teardown drains every version.</summary>
    private static async Task<string> NewBucket(FidelityContext ctx, string prefix)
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
