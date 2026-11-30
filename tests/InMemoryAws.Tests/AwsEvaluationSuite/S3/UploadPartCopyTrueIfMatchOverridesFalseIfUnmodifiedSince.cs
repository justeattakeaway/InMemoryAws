// Translated from behavioral/s3/check_upload_part_copy_true_if_match_overrides_false_if_unmodified_since.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-true-if-match-overrides-false-if-unmodified-since</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyTrueIfMatchOverridesFalseIfUnmodifiedSince
{
    private const string Check = "upload-part-copy-true-if-match-overrides-false-if-unmodified-since";
    private static readonly byte[] SourceBytes = "inventory|sku-4471|qty=12|bin=C7\ninventory|sku-4472|qty=3|bin=C8\n"u8.ToArray();
    private static readonly (string, string) NotHeld = ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    /// <summary>
    /// A false copy-source-if-unmodified-since alone refuses UploadPartCopy, but beside a true
    /// copy-source-if-match the part is copied and the completed object holds the source bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-true-if-match-overrides-false-if-unmodified-since")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-upcim-");

        const string srcKey = "stock/inventory.psv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = srcKey, InputStream = new MemoryStream(SourceBytes) });
        var head = await s3.GetObjectMetadataAsync(bucket, srcKey);
        var etag = head.ETag;
        var beforeWrite = S3Fidelity.Utc(head.LastModified) - TimeSpan.FromDays(1);

        const string dest = "copies/inventory.psv";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, dest)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, dest, uploadId));

        var alone = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, dest, uploadId, 1, srcKey, r => r.UnmodifiedSinceDate = beforeWrite),
            "expected the copy to be refused, but it was accepted");
        Ensure(alone == NotHeld, $"a false if-unmodified-since alone: expected {Py.Repr(NotHeld)}, got {Py.Repr(alone)}");
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = dest, UploadId = uploadId })).Parts ?? [];
        Ensure(parts.Count == 0, $"the refused copy must add no part, ListParts shows {Py.Repr(parts.Select(p => p.PartNumber).ToList())}");

        var copied = await S3Fidelity.CopyPart(s3, bucket, dest, uploadId, 1, srcKey, r =>
        {
            r.ETagToMatch = [etag];
            r.UnmodifiedSinceDate = beforeWrite;
        });
        Ensure(copied.ETag == etag, $"copied part ETag {Py.Repr(copied.ETag)}, source ETag {Py.Repr(etag)}");

        parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = dest, UploadId = uploadId })).Parts ?? [];
        var listed = parts.Select(p => (p.PartNumber, p.Size)).ToList();
        Ensure(listed is [var only] && only == (1, SourceBytes.Length), $"ListParts after the accepted copy: {Py.Repr(listed)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = dest, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, copied.ETag)] });
        using var read = await s3.GetObjectAsync(bucket, dest);
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(SourceBytes), $"completed object holds {Py.Repr(body)}, expected the source bytes");
    }
}
