// Translated from behavioral/s3/check_replica_storage_class_defaults_to_source_object_class.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.replica-storage-class-defaults-to-source-object-class</summary>
[Category("AwsEvaluationSuite")]
public sealed class ReplicaStorageClassDefaultsToSourceObjectClass
{
    /// <summary>
    /// A replication rule with no destination StorageClass writes each replica in its source
    /// object's storage class, while a rule naming a StorageClass overrides it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Destination.html
    /// </summary>
    [Test]
    [DisplayName("s3.replica-storage-class-defaults-to-source-object-class")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var source = FidelityContext.UniqueName("sim2real-srr-src-");
        var target = FidelityContext.UniqueName("sim2real-srr-dst-");

        // The check creates an IAM role (and its inline policy) only to name it here; the cloud checks no role it doesn't have.
        var roleArn = ctx.RoleArn(FidelityContext.UniqueName("sim2real-srr-role-"));
        await VersionedBucket(ctx, s3, source);
        await VersionedBucket(ctx, s3, target);

        // fixed-wait: IAM exposes no condition for a new role becoming assumable by S3, and an
        // object written before then would fail replication.
        await ctx.Delay(TimeSpan.FromSeconds(15));

        var pinned = S3Fidelity.Rule("pinned", 2, "pinned/", $"arn:aws:s3:::{target}");
        pinned.Destination.StorageClass = S3StorageClass.OneZoneInfrequentAccess;
        await S3Fidelity.PutReplication(s3, source, roleArn, S3Fidelity.Rule("inherit", 1, "inherit/", $"arn:aws:s3:::{target}"), pinned);
        var stored = (await s3.GetBucketReplicationAsync(new GetBucketReplicationRequest { BucketName = source })).Configuration.Rules;
        var inheritDest = stored.First(r => r.Id == "inherit").Destination;
        Ensure(inheritDest.StorageClass is null, $"the rule written without a StorageClass reads back StorageClass={Py.Repr(inheritDest.StorageClass?.Value)}");

        var writes = new Dictionary<string, string?>
        {
            ["inherit/infrequent.txt"] = "STANDARD_IA",
            ["inherit/standard.txt"] = null,
            ["pinned/standard.txt"] = null,
        };
        foreach (var (key, storageClass) in writes)
        {
            var request = new PutObjectRequest { BucketName = source, Key = key, ContentBody = $"payload of {key}" };
            if (storageClass is not null)
            {
                request.StorageClass = new S3StorageClass(storageClass);
            }

            await s3.PutObjectAsync(request);
        }

        foreach (var key in writes.Keys)
        {
            await WaitCompleted(ctx, s3, source, key);
        }

        var expected = new Dictionary<string, string?>
        {
            ["inherit/infrequent.txt"] = "STANDARD_IA",
            ["inherit/standard.txt"] = "STANDARD",
            ["pinned/standard.txt"] = "ONEZONE_IA",
        };
        var seen = new Dictionary<string, string?>();
        foreach (var key in writes.Keys)
        {
            var head = await S3Fidelity.HeadObject(s3, target, key);
            Ensure(head.ReplicationStatus?.Value == "REPLICA", $"{Py.Repr(key)} in the destination has ReplicationStatus {Py.Repr(head.ReplicationStatus?.Value)}");
            seen[key] = string.IsNullOrEmpty(head.StorageClass?.Value) ? "STANDARD" : head.StorageClass.Value;
            var body = await S3Fidelity.GetBytes(s3, target, key);
            Ensure(body.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes($"payload of {key}")), $"replica {Py.Repr(key)} holds {Py.Repr(body)}");
        }

        Ensure(Py.Equal(seen, expected), $"replica storage classes were {Py.Repr(seen)}, expected {Py.Repr(expected)}");

        var listed = new Dictionary<string, string?>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = target, ContinuationToken = token });
            foreach (var o in page.S3Objects ?? [])
            {
                listed[o.Key] = o.StorageClass?.Value;
            }

            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        Ensure(Py.Equal(listed, expected), $"ListObjectsV2 on the destination reported {Py.Repr(listed)}");
    }

    /// <summary><c>_versioned_bucket(ctx, s3, name)</c>: creates the bucket, versioning enabled, purged at cleanup.</summary>
    private static async Task VersionedBucket(FidelityContext ctx, IAmazonS3 s3, string name)
    {
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await S3Fidelity.SetVersioning(s3, name, VersionStatus.Enabled);
    }

    /// <summary><c>_wait_completed(ctx, s3, bucket, key)</c>: polls the source object until its replication status is COMPLETED.</summary>
    private static async Task WaitCompleted(FidelityContext ctx, IAmazonS3 s3, string bucket, string key)
    {
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);
        while (true)
        {
            var status = (await S3Fidelity.HeadObject(s3, bucket, key)).ReplicationStatus?.Value;
            if (status == "COMPLETED")
            {
                return;
            }

            Ensure(status != "FAILED", $"replication of {Py.Repr(key)} reported FAILED");
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{Py.Repr(key)} still had ReplicationStatus {Py.Repr(status)} at the deadline");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2), ctx.CancellationToken);
        }
    }
}
