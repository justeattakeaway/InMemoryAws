// Translated from behavioral/s3/check_upload_part_copy_if_none_match_false_beside_true_if_modified_since_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-if-none-match-false-beside-true-if-modified-since-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIfNoneMatchFalseBesideTrueIfModifiedSinceRejected
{
    private const string Check = "upload-part-copy-if-none-match-false-beside-true-if-modified-since-rejected";
    private const string OtherETag = "\"00000000000000000000000000000000\"";
    private static readonly byte[] SourceBytes = "ledger-row-0001;ledger-row-0002;ledger-row-0003;ledger-row-0004\n"u8.ToArray();
    private static readonly (int, string, string) NotHeld = (412, "PreconditionFailed", "At least one of the pre-conditions you specified did not hold");

    /// <summary>
    /// UploadPartCopy refuses with 412 when copy-source-if-none-match is false even though
    /// copy-source-if-modified-since is true, adds no part, and copies once the ETag differs.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-if-none-match-false-beside-true-if-modified-since-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-upcnm-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source/ledger.txt", InputStream = new MemoryStream(SourceBytes) });
        var head = await s3.GetObjectMetadataAsync(bucket, "source/ledger.txt");
        var etag = head.ETag;
        var aDayBefore = S3Fidelity.Utc(head.LastModified) - TimeSpan.FromDays(1);

        const string key = "assembled/ledger.txt";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        var (code, status, message) = await S3Fidelity.BotoError(
            () => S3Fidelity.CopyPart(s3, bucket, key, uploadId, 1, "source/ledger.txt", r =>
            {
                r.ETagsToNotMatch = [etag];
                r.ModifiedSinceDate = aDayBefore;
            }),
            "expected the copy to be refused, but it was accepted");
        var got = (status, code, message);
        Ensure(got == NotHeld, $"if-none-match false with if-modified-since true: expected {Py.Repr(NotHeld)}, got {Py.Repr(got)}");

        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        Ensure(parts.Count == 0, $"the refused copy must add no part, ListParts shows {Py.Repr(parts.Select(p => p.PartNumber).ToList())}");

        var copied = await S3Fidelity.CopyPart(s3, bucket, key, uploadId, 1, "source/ledger.txt", r =>
        {
            r.ETagsToNotMatch = [OtherETag];
            r.ModifiedSinceDate = aDayBefore;
        });
        Ensure(copied.ETag == etag, $"whole-object part copy ETag {Py.Repr(copied.ETag)}, source ETag {Py.Repr(etag)}");

        parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        var listed = parts.Select(p => (p.PartNumber, p.Size, p.ETag)).ToList();
        Ensure(listed is [var only] && only == (1, SourceBytes.Length, etag), $"ListParts after the accepted copy: {Py.Repr(listed)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, copied.ETag)] });
        using var read = await s3.GetObjectAsync(bucket, key);
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(SourceBytes), $"assembled object holds {Py.Repr(body)}, expected the source bytes");
    }
}
