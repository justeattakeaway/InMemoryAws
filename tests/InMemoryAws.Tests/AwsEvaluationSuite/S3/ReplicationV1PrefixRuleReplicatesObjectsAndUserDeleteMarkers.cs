// Translated from behavioral/s3/check_replication_v1_prefix_rule_replicates_objects_and_user_delete_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replication-v1-prefix-rule-replicates-objects-and-user-delete-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicationV1PrefixRuleReplicatesObjectsAndUserDeleteMarkers
{
    private const string Check = "replication-v1-prefix-rule-replicates-objects-and-user-delete-markers";

    /// <summary>
    /// A rule-level Prefix (XML V1) replication rule reads back without a Filter, copies only keys
    /// under its prefix, and replicates the delete marker a user's unversioned delete leaves.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/replication-add-config.html
    /// </summary>
    [Test]
    [DisplayName("s3.replication-v1-prefix-rule-replicates-objects-and-user-delete-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = await VersionedBucket(ctx, s3, "sim2real-v1src-");
        var dest = await VersionedBucket(ctx, s3, "sim2real-v1dst-");
        // The check creates an IAM role (and its inline policy), and waits for it to exist, only to name
        // it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-s3v1rep-"));

#pragma warning disable CS0618 // The check writes and reads the V1 schema's rule-level Prefix.
        var rule = new ReplicationRule
        {
            Id = "v1-keep",
            Prefix = "keep/",
            Status = ReplicationRuleStatus.Enabled,
            Destination = new ReplicationDestination { BucketArn = $"arn:aws:s3:::{dest}" },
        };
        await S3Fidelity.PutReplication(s3, source, roleArn, rule);
        ctx.OnCleanup(() => s3.DeleteBucketReplicationAsync(new DeleteBucketReplicationRequest { BucketName = source }));

        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration;
        Ensure(stored.Role == roleArn, "GetBucketReplication returned a different role ARN");
        Ensure(stored.Rules.Count == 1, $"expected one rule back, got {stored.Rules.Count}");
        var got = stored.Rules[0];
        Ensure(got.Prefix == "keep/", $"the V1 rule's Prefix read back as {Py.Repr(got.Prefix)}");
#pragma warning restore CS0618
        Ensure(got.Filter is null, $"a V1 rule read back with a Filter: {Py.Repr(got.Filter?.Prefix)}");
        Ensure(
            got.DeleteMarkerReplication is null,
            $"a V1 rule read back with DeleteMarkerReplication: {Py.Repr(got.DeleteMarkerReplication?.Status?.Value)}");
        Ensure(got.Destination.BucketArn == $"arn:aws:s3:::{dest}", $"destination read back as {Py.Repr(got.Destination.BucketArn)}");

        var body = Encoding.UTF8.GetBytes("replicated under the V1 prefix\n");
        // The out-of-prefix key is written first, so it has had longer than the in-prefix control.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = "skip/doc.txt", ContentBody = "outside the prefix\n" });
        var started = FidelityTime.StartNew();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = source, Key = "keep/doc.txt", InputStream = new MemoryStream(body) });

        var replica = await WaitFor(ctx, () => Head(s3, dest, "keep/doc.txt"), r => r is not null, "the in-prefix object reaching the destination");
        var latency = started.Elapsed.TotalSeconds;
        Ensure(
            replica!.ReplicationStatus?.Value == "REPLICA",
            $"the destination copy carries ReplicationStatus {Py.Repr(replica.ReplicationStatus?.Value)}");
        var copied = await S3Fidelity.GetBytes(s3, dest, "keep/doc.txt");
        Ensure(copied.AsSpan().SequenceEqual(body), $"the replica's bytes differ: {Py.Repr(Encoding.UTF8.GetString(copied))}");
        await WaitFor(
            ctx,
            async () => (await s3.GetObjectMetadataAsync(source, "keep/doc.txt")).ReplicationStatus?.Value == "COMPLETED",
            done => done,
            "the source object's ReplicationStatus reaching COMPLETED");

        var outside = await s3.GetObjectMetadataAsync(source, "skip/doc.txt");
        Ensure(
            outside.ReplicationStatus is null,
            $"a key outside the rule's prefix carries ReplicationStatus {Py.Repr(outside.ReplicationStatus?.Value)}");
        await HoldAbsent(ctx, s3, dest, "skip/doc.txt", Math.Max(10.0, Math.Min(latency, 120.0)));

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = source, Key = "keep/doc.txt" });
        Ensure((await S3Fidelity.DeleteMarkers(s3, source, "keep/doc.txt")).Count > 0, "the unversioned delete left no delete marker");
        var marker = await WaitFor(
            ctx,
            () => S3Fidelity.DeleteMarkers(s3, dest, "keep/doc.txt"),
            m => m.Count > 0,
            "the user's delete marker reaching the destination");
        Ensure(
            marker.Count == 1 && marker[0].IsLatest == true,
            $"the destination's delete markers for the key are [{string.Join(", ", marker.Select(m => $"{{'VersionId': {Py.Repr(m.VersionId)}, 'IsLatest': {Py.Repr(m.IsLatest)}}}"))}]");
        Ensure(await Head(s3, dest, "keep/doc.txt") is null, "the destination still serves the key after its delete marker replicated");
        var versions = await S3Fidelity.Versions(s3, dest, "keep/doc.txt");
        Ensure(
            versions.Select(v => v.Key).SequenceEqual(["keep/doc.txt"]),
            $"the replicated delete marker must leave the replica version in place; versions [{string.Join(", ", versions.Select(v => Py.Repr(v.Key)))}]");
        Ensure(await Head(s3, dest, "skip/doc.txt") is null, "a key outside the rule's prefix reached the destination after later in-prefix events");
    }

    /// <summary>Poll <paramref name="read"/> until it is truthy, inside the check's remaining time.</summary>
    private static async Task<T> WaitFor<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> truthy, string what, double capSeconds = 900.0)
    {
        var deadline = Math.Max(30.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        var pause = 1.0;
        while (true)
        {
            var got = await read();
            if (truthy(got))
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} did not happen before the deadline");
            }

            await ctx.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 10.0);
        }
    }

    private static async Task<GetObjectMetadataResponse?> Head(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            return await s3.GetObjectMetadataAsync(bucket, key);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.ErrorCode == "NoSuchKey")
        {
            return null;
        }
    }

    /// <summary>
    /// Re-read <paramref name="key"/> in <paramref name="bucket"/> for <paramref name="holdSeconds"/> (the
    /// in-prefix control's own latency, floored); each read must find neither the object nor any version of it.
    /// </summary>
    private static async Task HoldAbsent(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, double holdSeconds)
    {
        var deadline = Math.Max(5.0, Math.Min(holdSeconds, ctx.TimeLeftSeconds - 120.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            Ensure(await Head(s3, bucket, key) is null, "a key outside the rule's prefix was replicated");
            var page = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key })).Versions ?? [];
            Ensure(
                page.Count == 0,
                $"the destination lists versions of a key outside the rule's prefix: [{string.Join(", ", page.Select(v => Py.Repr(v.Key)))}]");
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                return;
            }

            await ctx.Delay(TimeSpan.FromSeconds(2.0));
        }
    }

    private static async Task<string> VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string prefix)
    {
        var name = await S3Fidelity.CreateBucket(ctx, prefix);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.PutVersioning(s3, name, "Enabled");
        return name;
    }
}
