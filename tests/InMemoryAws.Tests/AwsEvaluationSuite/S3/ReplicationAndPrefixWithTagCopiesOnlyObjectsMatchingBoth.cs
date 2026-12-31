// Translated from behavioral/s3/check_replication_and_prefix_with_tag_copies_only_objects_matching_both.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-and-prefix-with-tag-copies-only-objects-matching-both</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationAndPrefixWithTagCopiesOnlyObjectsMatchingBoth
{
    private const string Check = "replication-and-prefix-with-tag-copies-only-objects-matching-both";
    private const string Prefix = "outbound/";
    private const string TagKey = "ship";
    private const string TagValue = "yes";
    private const string TagRepr = "{'Key': 'ship', 'Value': 'yes'}";

    /// <summary>
    /// A replication rule whose And filter joins a prefix and a tag copies an object only when it
    /// has both: the match replicates with its bytes and tag, and prefix-only or tag-only objects get
    /// no ReplicationStatus and never reach the destination.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-and-prefix-with-tag-copies-only-objects-matching-both")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rpt-role-"));
        var dest = await VersionedBucket(ctx, "sim2real-rpt-dst-");
        var source = await VersionedBucket(ctx, "sim2real-rpt-src-");

        await Install(ctx, s3, source, roleArn, new ReplicationRule
        {
            Id = "prefix-and-tag",
            Status = ReplicationRuleStatus.Enabled,
            Priority = 1,
            Filter = new ReplicationRuleFilter
            {
                And = new ReplicationRuleAndOperator { Prefix = Prefix, Tags = [new Tag { Key = TagKey, Value = TagValue }] },
            },
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        });
        var ruleFilter = $"{{'And': {{'Prefix': {Py.Repr(Prefix)}, 'Tags': [{TagRepr}]}}}}";
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var filters = "[" + string.Join(", ", stored.Select(r => ReplicationReadBack.FilterRepr(r.Filter))) + "]";
        Ensure(filters == $"[{ruleFilter}]", $"GetBucketReplication filters {filters}, expected [{ruleFilter}]");

        var payload = $"cargo bound for {dest}";
        var (key, first) = await FirstPending(ctx, s3, source, payload);
        Ensure(
            first is "PENDING" or "COMPLETED",
            $"the matching object {Py.Repr(key)} started with ReplicationStatus {Py.Repr(first)}");

        var misses = new Dictionary<string, string?>
        {
            [$"{Prefix}untagged"] = null,
            [$"{Prefix}other-value"] = "ship=no",
            ["inbound/tagged"] = $"{TagKey}={TagValue}",
        };
        var statuses = new Dictionary<string, string?>();
        foreach (var (name, tagging) in misses)
        {
            await s3.PutObjectAsync(WithTagging(new PutObjectRequest { BucketName = source, Key = name, ContentBody = payload }, tagging));
            statuses[name] = (await s3.GetObjectMetadataAsync(source, name)).ReplicationStatus?.Value;
        }

        Ensure(
            statuses.Values.All(v => v is null),
            $"objects missing the prefix or the tag carry ReplicationStatus {Py.Repr(statuses)}; S3 sets it " +
            "only on objects a rule selects");

        var limit = WaitCap(ctx, 600.0);
        var clock = FidelityTime.StartNew();
        var status = first;
        while (status != "COMPLETED")
        {
            Ensure(status == "PENDING", $"{Py.Repr(key)} replication ended {Py.Repr(status)}, expected COMPLETED");
            if (clock.Elapsed.TotalSeconds > limit)
            {
                throw Fail($"{Py.Repr(key)} still {Py.Repr(status)} after {limit:F0}s");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
            status = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
        }

        var latency = clock.Elapsed.TotalSeconds;
        using (var replica = await s3.GetObjectAsync(dest, key))
        {
            Ensure(Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica)) == payload, $"the replica of {Py.Repr(key)} holds different bytes");
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"the destination copy reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
        }

        Ensure(
            await TagOf(s3, dest, key) == $"[{TagRepr}]",
            $"the replica carries tags {await TagOf(s3, dest, key)}, expected [{TagRepr}]");

        // The misses were written after the match was already marked, so hold their absence for a
        // window sized from the match's own measured replication time.
        var window = Math.Min(Math.Max(10.0, 3.0 * latency), WaitCap(ctx, 300.0));
        var hold = FidelityTime.StartNew();
        var arrived = new SortedSet<string>(StringComparer.Ordinal);
        while (true)
        {
            foreach (var name in misses.Keys)
            {
                if (await DestHas(s3, dest, name))
                {
                    arrived.Add(name);
                }
            }

            if (hold.Elapsed.TotalSeconds >= window)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }

        Ensure(arrived.Count == 0, $"objects outside the And filter reached the destination: {Py.Repr(arrived.ToList())}");
        var after = new Dictionary<string, string?>();
        foreach (var name in misses.Keys)
        {
            after[name] = (await s3.GetObjectMetadataAsync(source, name)).ReplicationStatus?.Value;
        }

        Ensure(after.Values.All(v => v is null), $"misses later gained ReplicationStatus {Py.Repr(after)}");
    }

    /// <summary>Seconds a wait may use: <paramref name="cap"/>, held under the runner's remaining budget, never below 5 s.</summary>
    private static double WaitCap(FidelityContext ctx, double cap) => Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 30.0));

    private static PutObjectRequest WithTagging(PutObjectRequest request, string? tagging)
    {
        if (!string.IsNullOrEmpty(tagging))
        {
            var pair = tagging.Split('=');
            request.TagSet = [new Tag { Key = pair[0], Value = pair[1] }];
        }

        return request;
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }

    /// <summary>PutBucketReplication, retried while a new role is not yet usable (4xx only, bounded).</summary>
    private static async Task Install(FidelityContext ctx, IAmazonS3 s3, string bucket, string role, ReplicationRule rule)
    {
        var limit = WaitCap(ctx, 90.0);
        var clock = FidelityTime.StartNew();
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, bucket, role, rule));
            if (error is null)
            {
                return;
            }

            if ((int)error.StatusCode >= 500 || attempt == 10 || clock.Elapsed.TotalSeconds > limit)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * attempt, 10.0)));
        }
    }

    private static async Task<string> TagOf(IAmazonS3 s3, string bucket, string key)
    {
        var tags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging;
        return ReplicationReadBack.TagsRepr(tags);
    }

    private static async Task<bool> DestHas(IAmazonS3 s3, string bucket, string key)
    {
        var error = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        if (error is null)
        {
            return true;
        }

        if (S3Fidelity.HeadError(error).Code == "404")
        {
            return false;
        }

        throw error.Exception;
    }

    /// <summary>
    /// Write fresh matching keys until S3 marks one for replication; return (key, status).
    /// A configuration that already reads back can reach the write path a little later, and
    /// the status is decided per write, so each round writes a new key.
    /// </summary>
    private static async Task<(string Key, string Status)> FirstPending(FidelityContext ctx, IAmazonS3 s3, string bucket, string body)
    {
        var limit = WaitCap(ctx, 180.0);
        var clock = FidelityTime.StartNew();
        var n = 0;
        while (true)
        {
            n++;
            var key = $"{Prefix}match-{n.ToString("00", CultureInfo.InvariantCulture)}";
            await s3.PutObjectAsync(WithTagging(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body }, $"{TagKey}={TagValue}"));
            var status = (await s3.GetObjectMetadataAsync(bucket, key)).ReplicationStatus?.Value;
            if (status is not null)
            {
                return (key, status);
            }

            if (n >= 15 || clock.Elapsed.TotalSeconds > limit)
            {
                throw Fail($"no object under {Py.Repr(Prefix)} tagged {TagRepr} got a ReplicationStatus after {n} writes");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
