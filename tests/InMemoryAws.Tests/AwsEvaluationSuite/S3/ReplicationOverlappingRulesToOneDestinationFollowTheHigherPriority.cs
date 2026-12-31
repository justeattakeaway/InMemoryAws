// Translated from behavioral/s3/check_replication_overlapping_rules_to_one_destination_follow_the_higher_priority.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-overlapping-rules-to-one-destination-follow-the-higher-priority</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationOverlappingRulesToOneDestinationFollowTheHigherPriority
{
    private const string Check = "replication-overlapping-rules-to-one-destination-follow-the-higher-priority";
    private const double ReplicateTimeoutSeconds = 600.0;
    private const string RouteTag = "route=cold";

    /// <summary>
    /// When two replication rules into one destination both match an object, its replica takes
    /// the higher-Priority rule's storage class, and swapping the priorities swaps the outcome.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-overlapping-rules-to-one-destination-follow-the-higher-priority")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        var source = await VersionedBucket(ctx, s3, "sim2real-prio-src-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-prio-dst-");
        var roleArn = await S3Fidelity.ReplicationRole(ctx, FidelityContext.UniqueName("sim2real-repl-prio-"), source, [dest], writes: ["s3:ReplicateObject", "s3:ReplicateTags"], condition: $$$"""{"StringEquals": {"aws:SourceAccount": "{{{ctx.Account}}}"}}""");

        await Configure(ctx, s3, source, roleArn, Rules(dest, prefixPriority: 2, tagPriority: 1));
        await Put(s3, source, "batch/both-a.csv", "a", RouteTag);
        await Put(s3, source, "loose/tag-only.csv", "t", RouteTag);
        await Put(s3, source, "batch/prefix-only.csv", "p", null);

        var both = await ReplicaClass(ctx, s3, source, dest, "batch/both-a.csv");
        Ensure(
            both == "STANDARD_IA",
            $"an object matching both rules replicated as {Py.Repr(both)}; the prefix rule has priority 2");
        var tagOnly = await ReplicaClass(ctx, s3, source, dest, "loose/tag-only.csv");
        Ensure(tagOnly == "ONEZONE_IA", $"an object matching only the tag rule replicated as {Py.Repr(tagOnly)}");
        var prefixOnly = await ReplicaClass(ctx, s3, source, dest, "batch/prefix-only.csv");
        Ensure(
            prefixOnly == "STANDARD_IA",
            $"an object matching only the prefix rule replicated as {Py.Repr(prefixOnly)}");

        await Configure(ctx, s3, source, roleArn, Rules(dest, prefixPriority: 1, tagPriority: 2));
        var rules = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var ranks = rules.ToDictionary(r => r.Id, r => r.Priority);
        Ensure(
            ranks.Count == 2 && ranks.GetValueOrDefault("by-tag") == 2 && ranks.GetValueOrDefault("by-prefix") == 1,
            $"the swapped configuration reads {{{string.Join(", ", ranks.Select(p => $"{Py.Repr(p.Key)}: {p.Value}"))}}}");
        await Put(s3, source, "batch/both-b.csv", "b", RouteTag);
        var swapped = await ReplicaClass(ctx, s3, source, dest, "batch/both-b.csv");
        Ensure(
            swapped == "ONEZONE_IA",
            $"after the tag rule took priority 2 a doubly matched object replicated as {Py.Repr(swapped)}");
        var body = System.Text.Encoding.UTF8.GetString(await S3Fidelity.GetBytes(s3, dest, "batch/both-b.csv"));
        Ensure(body == "b", $"the replica of batch/both-b.csv holds {Py.Repr(body)}");
    }

    private static Task Put(IAmazonS3 s3, string bucket, string key, string body, string? tagging)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body };
        if (tagging is not null)
        {
            var (tagKey, tagValue) = (tagging.Split('=')[0], tagging.Split('=')[1]);
            request.TagSet = [new Tag { Key = tagKey, Value = tagValue }];
        }

        return s3.PutObjectAsync(request);
    }

    /// <summary>A prefix rule and a tag rule into one destination, each naming its own replica class.</summary>
    private static ReplicationRule[] Rules(string dest, int prefixPriority, int tagPriority)
    {
        var target = $"arn:aws:s3:::{dest}";
        return
        [
            new ReplicationRule
            {
                Id = "by-tag",
                Status = ReplicationRuleStatus.Enabled,
                Priority = tagPriority,
                Filter = new ReplicationRuleFilter { Tag = new Tag { Key = "route", Value = "cold" } },
                DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                Destination = new ReplicationDestination { BucketArn = target, StorageClass = S3StorageClass.OneZoneInfrequentAccess },
            },
            new ReplicationRule
            {
                Id = "by-prefix",
                Status = ReplicationRuleStatus.Enabled,
                Priority = prefixPriority,
                Filter = new ReplicationRuleFilter { Prefix = "batch/" },
                DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
                Destination = new ReplicationDestination { BucketArn = target, StorageClass = S3StorageClass.StandardInfrequentAccess },
            },
        ];
    }

    /// <summary>PutBucketReplication, retried while S3 cannot yet assume the newly created role.</summary>
    private static async Task Configure(FidelityContext ctx, IAmazonS3 s3, string source, string roleArn, ReplicationRule[] rules)
    {
        var deadline = TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(120.0, ctx.TimeLeftSeconds - 120.0)));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => S3Fidelity.PutReplication(s3, source, roleArn, rules));
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidRequest" || clock.Elapsed > deadline)
            {
                throw error.Exception;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }

        throw Fail("PutBucketReplication never accepted the new replication role");
    }

    /// <summary>Storage class of <paramref name="key"/>'s replica once the source reports it COMPLETED.</summary>
    private static async Task<string> ReplicaClass(FidelityContext ctx, IAmazonS3 s3, string source, string dest, string key)
    {
        var deadline = TimeSpan.FromSeconds(Math.Max(60.0, Math.Min(ReplicateTimeoutSeconds, ctx.TimeLeftSeconds - 90.0)));
        var clock = FidelityTime.StartNew();
        string? status = null;
        while (clock.Elapsed < deadline)
        {
            status = (await s3.GetObjectMetadataAsync(source, key)).ReplicationStatus?.Value;
            if (status == "COMPLETED")
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(status == "COMPLETED", $"{Py.Repr(key)} reached replication status {Py.Repr(status)}, not COMPLETED");
        var replica = await s3.GetObjectMetadataAsync(dest, key);
        Ensure(
            replica.ReplicationStatus?.Value == "REPLICA",
            $"the destination copy of {Py.Repr(key)} reports {Py.Repr(replica.ReplicationStatus?.Value)}");
        return replica.StorageClass?.Value ?? "STANDARD";
    }

    /// <summary>Create a versioned bucket in the check's region, its teardown registered at once.</summary>
    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
