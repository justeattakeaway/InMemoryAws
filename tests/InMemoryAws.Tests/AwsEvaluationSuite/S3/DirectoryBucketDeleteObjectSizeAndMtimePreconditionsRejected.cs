// Translated from behavioral/s3/check_directory_bucket_delete_object_size_and_mtime_preconditions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-object-size-and-mtime-preconditions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectSizeAndMtimePreconditionsRejected
{
    /// <summary>Availability Zone ids that host S3 Express One Zone directory buckets, per Region.</summary>
    private static readonly Dictionary<string, string> Zones = new(StringComparer.Ordinal) { ["us-west-2"] = "usw2-az1", ["us-east-1"] = "use1-az4" };

    private static readonly (string, string) Failed = ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    private static readonly byte[] Body = "eleven byte"u8.ToArray();

    /// <summary>
    /// In a directory bucket, DeleteObject conditioned on a wrong size or modification time is
    /// 412 PreconditionFailed and keeps the object; matching values delete it, and the same
    /// condition on the deleted key is NoSuchKey.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-object-size-and-mtime-preconditions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(Zones.TryGetValue(ctx.Region, out var zone), $"no directory-bucket Availability Zone id is known for Region {Py.Repr(ctx.Region)}");
        var control = ctx.S3Control;
        var s3 = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-dcd-")}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(control, bucket));

        const string key = "ledger/entry.bin";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Body) });
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ContentLength == Body.Length, $"stored size is {head.ContentLength}");
        var modified = head.LastModified!.Value;

        var got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = Body.Length + 1 }),
            "expected a refusal, but the call succeeded");
        Ensure(got == Failed, $"DeleteObject with a size one byte too large gave {S3Fidelity.Repr(got)}");
        var earlier = modified - TimeSpan.FromDays(1);
        got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchLastModifiedTime = earlier }),
            "expected a refusal, but the call succeeded");
        Ensure(got == Failed, $"DeleteObject with a modification time a day early gave {S3Fidelity.Repr(got)}");

        var (kept, keptError) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        Ensure(
            kept is not null && kept.ETag == head.ETag,
            $"after two refused deletes the object reads {(kept is null ? ((int?)keptError?.StatusCode)?.ToString() : Py.Repr(kept.ETag))}, expected it unchanged");
        Ensure((await S3Fidelity.GetBytes(s3, bucket, key)).SequenceEqual(Body), "the object's bytes changed after the refused deletes");

        var done = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = Body.Length, IfMatchLastModifiedTime = modified });
        Ensure((int)done.HttpStatusCode == 204, $"DeleteObject with the object's own size and time answered {(int)done.HttpStatusCode}");
        var gone = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, key));
        Ensure(gone is not null && (int)gone.StatusCode == 404, $"after the matching delete HeadObject answered {(gone is null ? "200" : ((int)gone.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture))}, expected 404");

        got = await S3Fidelity.ClientError(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, IfMatchSize = Body.Length }),
            "expected a refusal, but the call succeeded");
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"a size-conditioned delete of the deleted key gave {S3Fidelity.Repr(got)}");
    }
}
