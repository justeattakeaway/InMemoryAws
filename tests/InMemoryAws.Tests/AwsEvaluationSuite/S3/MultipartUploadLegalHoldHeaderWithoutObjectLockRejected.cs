// Translated from behavioral/s3/check_multipart_upload_legal_hold_header_without_object_lock_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-upload-legal-hold-header-without-object-lock-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartUploadLegalHoldHeaderWithoutObjectLockRejected
{
    private static readonly (string?, string?) MissingLock = ("InvalidRequest", "Bucket is missing ObjectLockConfiguration");

    /// <summary>
    /// CreateMultipartUpload with a legal-hold header is refused on a bucket without Object Lock and
    /// opens no upload; without the header it completes there, and with it on an Object Lock bucket
    /// the completed object carries the hold.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-upload-legal-hold-header-without-object-lock-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var part = S3Fidelity.Repeat('x', 5 * 1024 * 1024);
        var plain = await S3Fidelity.CreateBucket(ctx, "sim2real-mplh-");
        await S3Fidelity.PutVersioning(s3, plain, "Enabled");
        const string key = "archive/backup.tar";

        var got = await S3Fidelity.ClientError(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = plain, Key = key, ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On }),
            "the call was expected to be refused but returned");
        Ensure(got == MissingLock, $"CreateMultipartUpload with a legal-hold header gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(MissingLock)}");
        var opened = await S3Fidelity.OpenUploadIdsOnKey(s3, plain, key);
        Ensure(opened.Count == 0, $"the refused CreateMultipartUpload left {opened.Count} upload(s) open");

        // Legal neighbour: the same upload without the header completes on the same bucket.
        var done = await Multipart(plain, null);
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = plain, Key = key, VersionId = done.VersionId });
        Ensure(head.ContentLength == part.Length + 4, $"the completed object is {head.ContentLength} bytes");
        Ensure(
            head.ObjectLockLegalHoldStatus is null,
            $"an object in a bucket without Object Lock reports hold {Py.Repr(head.ObjectLockLegalHoldStatus?.Value)}");

        // Twin: with Object Lock on the bucket, the header-carrying upload completes under the hold.
        var locked = await S3Fidelity.CreateBucket(ctx, "sim2real-mplh-lk-", objectLockEnabled: true);
        var held = await Multipart(locked, ObjectLockLegalHoldStatus.On);
        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = locked, Key = key, VersionId = held.VersionId })).LegalHold;
        Ensure(hold?.Status?.Value == "ON", $"GetObjectLegalHold on the completed held upload returned {Py.Repr(hold?.Status?.Value)}");
        var size = (await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = locked, Key = key, VersionId = held.VersionId })).ContentLength;
        Ensure(size == part.Length + 4, $"the held multipart object is {size} bytes");

        // Upload two parts under one upload and complete it; the CompleteMultipartUpload answer.
        async Task<CompleteMultipartUploadResponse> Multipart(string bucket, ObjectLockLegalHoldStatus? legalHold)
        {
            var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = key,
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
                ObjectLockLegalHoldStatus = legalHold,
            });
            var parts = new List<PartETag>();
            foreach (var (number, data) in new[] { (1, part), (2, "tail"u8.ToArray()) })
            {
                var sent = await s3.UploadPartAsync(new UploadPartRequest
                {
                    BucketName = bucket,
                    Key = key,
                    UploadId = upload.UploadId,
                    PartNumber = number,
                    InputStream = new MemoryStream(data),
                    ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
                });
                parts.Add(new PartETag { PartNumber = number, ETag = sent.ETag, ChecksumCRC32 = sent.ChecksumCRC32 });
            }

            return await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = upload.UploadId, PartETags = parts });
        }
    }
}
