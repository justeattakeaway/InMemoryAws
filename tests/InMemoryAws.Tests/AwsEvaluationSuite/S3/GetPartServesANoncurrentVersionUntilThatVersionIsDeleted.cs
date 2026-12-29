// Translated from behavioral/s3/check_get_part_serves_a_noncurrent_version_until_that_version_is_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-serves-a-noncurrent-version-until-that-version-is-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartServesANoncurrentVersionUntilThatVersionIsDeleted
{
    private const string Check = "get-part-serves-a-noncurrent-version-until-that-version-is-deleted";
    private const string Key = "ledgers/2026/branch-totals.dat";

    /// <summary>
    /// In a versioned bucket GetPart keeps serving a completed upload's part, range included, after
    /// an overwrite makes that version noncurrent; deleting the version makes it NoSuchUpload.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-serves-a-noncurrent-version-until-that-version-is-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3VersionedUploads.NewBucket(ctx, "sim2real-behav-gpver-", Check);

        var first = Encoding.UTF8.GetBytes(
            "branch,total\n" + string.Concat(Enumerable.Range(0, 40).Select(n => string.Create(CultureInfo.InvariantCulture, $"b{n:000},{n * 37}\n"))));
        var uploadId = S3VersionedUploads.OpaqueId(
            (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId, "CreateMultipartUpload UploadId");
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, first);
        var done = await S3Fidelity.Complete(s3, bucket, Key, uploadId, S3Fidelity.Part(1, etag));
        var built = S3VersionedUploads.OpaqueId(done.VersionId, "the completed upload's VersionId");

        var (whole, wholeBody) = await S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1);
        Ensure(wholeBody.SequenceEqual(first), "GetPart on the current version read back other bytes");
        Ensure(whole.VersionId == built, $"GetPart named version {Py.Repr(whole.VersionId)}, the upload built {Py.Repr(built)}");

        var second = "branch,total\nb000,1\n"u8.ToArray();
        var newer = S3VersionedUploads.OpaqueId((await S3BucketCompare.Put(s3, bucket, Key, second)).VersionId, "the overwrite's VersionId");
        Ensure(newer != built, $"the overwrite reported the same VersionId {Py.Repr(newer)} as the upload");
        using (var current = await s3.GetObjectAsync(bucket, Key))
        {
            Ensure(
                (await S3Fidelity.ReadBody(current)).SequenceEqual(second) && current.VersionId == newer,
                $"after the overwrite GetObject served version {Py.Repr(current.VersionId)}, expected {Py.Repr(newer)}");
        }

        var (ranged, rangedBody) = await S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1, "bytes=13-30");
        Ensure(rangedBody.SequenceEqual(first[13..31]), "a ranged GetPart of the noncurrent version read other bytes");
        Ensure(ranged.ContentRange == $"bytes 13-30/{first.Length}", $"the ranged GetPart came with ContentRange {Py.Repr(ranged.ContentRange)}");
        Ensure(ranged.VersionId == built, $"the ranged GetPart named version {Py.Repr(ranged.VersionId)}, the upload built {Py.Repr(built)}");

        await s3.DeleteObjectAsync(bucket, Key, built);
        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.GetPart(s3, bucket, Key, uploadId, 1, "bytes=13-30"), "expected a refusal, got a part");
        Ensure((status, code) == (404, "NoSuchUpload"), $"GetPart after its version was deleted answered {status} {Py.Repr(code)}, expected 404 NoSuchUpload");
        const string want = "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or deleted.";
        Ensure(message == want, $"the NoSuchUpload message was {Py.Repr(message)}");

        using var left = await s3.GetObjectAsync(bucket, Key);
        Ensure(
            (await S3Fidelity.ReadBody(left)).SequenceEqual(second) && left.VersionId == newer,
            $"deleting the upload's version changed the current object to version {Py.Repr(left.VersionId)}");
    }
}
