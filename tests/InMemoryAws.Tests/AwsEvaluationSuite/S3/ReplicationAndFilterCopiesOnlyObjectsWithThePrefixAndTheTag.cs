// Translated from behavioral/s3/check_replication_and_filter_copies_only_objects_with_the_prefix_and_the_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-and-filter-copies-only-objects-with-the-prefix-and-the-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationAndFilterCopiesOnlyObjectsWithThePrefixAndTheTag
{
    private const string Check = "replication-and-filter-copies-only-objects-with-the-prefix-and-the-tag";
    private const double ReplicationWaitSeconds = 900;
    private const string Match = "ship/match.txt";

    private static readonly (string Key, string Value) RouteTag = ("route", "copy");

    private static readonly (string Key, string Tagging)[] Objects =
    [
        ("ship/match.txt", "route=copy"),
        ("ship/untagged.txt", ""),
        ("ship/other-value.txt", "route=keep"),
        ("hold/tagged.txt", "route=copy"),
    ];

    /// <summary>
    /// A replication rule whose filter is And{Prefix, Tag} copies only an object with both the
    /// prefix and the tag: the replica carries its bytes and tag, and the other objects stay uncopied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-and-filter-copies-only-objects-with-the-prefix-and-the-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;

        // The check creates an IAM role S3 can assume only to name it here, and assumes it with STS until
        // it is usable; the cloud checks no role it doesn't have, so the role is usable at once.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-rpand-role-"));
        var source = await VersionedBucket(ctx, "sim2real-rpand-src-");
        var dest = await VersionedBucket(ctx, "sim2real-rpand-dst-");

        var filter = new ReplicationRuleFilter
        {
            And = new ReplicationRuleAndOperator { Prefix = "ship/", Tags = [new Tag { Key = RouteTag.Key, Value = RouteTag.Value }] },
        };
        await S3Fidelity.PutReplication(s3, source, roleArn, new ReplicationRule
        {
            Id = "prefix-and-tag",
            Priority = 1,
            Status = ReplicationRuleStatus.Enabled,
            Filter = filter,
            DeleteMarkerReplication = new DeleteMarkerReplication { Status = DeleteMarkerReplicationStatus.Disabled },
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        });
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules[0];
        Ensure(ReplicationReadBack.FilterRepr(stored.Filter) == ReplicationReadBack.FilterRepr(filter), $"the stored rule filter is {ReplicationReadBack.FilterRepr(stored.Filter)}");

        var bodies = Objects.ToDictionary(o => o.Key, o => $"{o.Key} {Guid.NewGuid():N}");
        foreach (var (key, tagging) in Objects)
        {
            var put = new PutObjectRequest { BucketName = source, Key = key, ContentBody = bodies[key] };
            if (tagging.Length > 0)
            {
                var pair = tagging.Split('=');
                put.TagSet = [new Tag { Key = pair[0], Value = pair[1] }];
            }

            await s3.PutObjectAsync(put);
        }

        var started = FidelityTime.StartNew();
        var status = await Poll(
            ctx,
            async () => (await s3.GetObjectMetadataAsync(source, Match)).ReplicationStatus?.Value,
            st => st == "COMPLETED",
            WaitSeconds(ctx, ReplicationWaitSeconds),
            $"{Py.Repr(Match)} to reach ReplicationStatus COMPLETED");
        var latency = started.Elapsed.TotalSeconds;
        Ensure(status == "COMPLETED", $"the matching object's ReplicationStatus is {Py.Repr(status)}");
        using (var replica = await s3.GetObjectAsync(dest, Match))
        {
            Ensure(
                replica.ReplicationStatus?.Value == "REPLICA",
                $"the replica reports ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
            var body = Encoding.UTF8.GetString(await S3Fidelity.ReadBody(replica));
            Ensure(body == bodies[Match], $"the replica holds {Py.Repr(body)}, not {Py.Repr(bodies[Match])}");
        }

        var replicaTags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = dest, Key = Match })).Tagging;
        var tagsRepr = ReplicationReadBack.TagsRepr(replicaTags);
        Ensure(
            tagsRepr == ReplicationReadBack.TagsRepr([new Tag { Key = RouteTag.Key, Value = RouteTag.Value }]),
            $"the replica carries tags {tagsRepr}, expected [{{'Key': 'route', 'Value': 'copy'}}]");

        // A rule matching nothing else leaves the other objects out; hold that over 3x the latency.
        var window = Math.Max(15.0, 3 * latency);
        var hold = FidelityTime.StartNew();
        while (true)
        {
            var extra = (await S3CoreFidelity.ListAllKeys(s3, dest)).Where(k => k != Match).Order(StringComparer.Ordinal).ToList();
            Ensure(extra.Count == 0, $"objects outside the And filter were replicated: {Py.Repr(extra)}");
            if (hold.Elapsed.TotalSeconds >= window)
            {
                break;
            }

            await ctx.Delay(TimeSpan.FromSeconds(Math.Max(2.0, window / 15))); // poll-interval: about 15 reads across the hold
        }

        foreach (var key in Objects.Select(o => o.Key).Where(k => k != Match).Order(StringComparer.Ordinal))
        {
            var head = await s3.GetObjectMetadataAsync(source, key);
            Ensure(
                head.ReplicationStatus is null,
                $"{Py.Repr(key)}, outside the And filter, reports ReplicationStatus {Py.Repr(head.ReplicationStatus?.Value)}");
        }
    }

    /// <summary>A wait under the check's remaining budget, never below a floor.</summary>
    private static double WaitSeconds(FidelityContext ctx, double cap) => Math.Max(30.0, Math.Min(cap, ctx.TimeLeftSeconds - 120.0));

    /// <summary>Read first, then every 2 s, until <paramref name="done"/>; raise quoting the last value on timeout.</summary>
    private static async Task<T> Poll<T>(FidelityContext ctx, Func<Task<T>> probe, Func<T, bool> done, double timeoutSeconds, string what)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var value = await probe();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > timeoutSeconds)
            {
                throw Fail($"timed out after {timeoutSeconds:F0}s waiting for {what}; last {Py.Repr(value)}");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, string prefix)
    {
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        return bucket;
    }
}
