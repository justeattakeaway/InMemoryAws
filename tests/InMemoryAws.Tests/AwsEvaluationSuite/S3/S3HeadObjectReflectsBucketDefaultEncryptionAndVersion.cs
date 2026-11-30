// Translated from behavioral/s3/check_s3_head_object_reflects_bucket_default_encryption_and_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-head-object-reflects-bucket-default-encryption-and-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3HeadObjectReflectsBucketDefaultEncryptionAndVersion
{
    private const string Check = "s3-head-object-reflects-bucket-default-encryption-and-version";

    /// <summary>
    /// A single-part multipart upload with no SSE header still inherits the bucket's default
    /// SSE-S3 encryption and mints a real version id, exactly like PutObject does: CompleteMultipartUpload
    /// is a distinct write path, so one envelope cannot stand in for the other.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-head-object-reflects-bucket-default-encryption-and-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-head-", tags: [("sim2real-check", Check)]);
        var key = Dir1 + Leaf;

        // boto3 sends CreateMultipartUpload with no Content-Type; the .NET SDK sends one it guessed from
        // the key's extension, so that header is dropped before signing.
        var bare = ctx.S3ClientBeforeSign(request => request.Headers.Remove("Content-Type"));
        var uploadId = (await bare.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var part = await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = 1, InputStream = new MemoryStream(Body) });
        var completed = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [new PartETag(1, part.ETag)],
        });
        Ensure(
            completed.ServerSideEncryptionMethod?.Value == "AES256",
            $"the bucket's default SSE-S3 rule must apply to a multipart upload that asked for none; CompleteMultipartUpload reports {Py.Repr(completed.ServerSideEncryptionMethod?.Value)}");

        var head = await S3Fidelity.HeadObject(s3, bucket, key);
        Ensure(head.ContentLength == 14, $"ContentLength is {Py.Repr(head.ContentLength)}, expected 14");
        Ensure(head.ServerSideEncryptionMethod?.Value == "AES256", $"HeadObject must report the inherited AES256; got {Py.Repr(head.ServerSideEncryptionMethod?.Value)}");
        Ensure(
            head.ServerSideEncryptionKeyManagementServiceKeyId is null,
            $"an SSE-S3 object carries no KMS key id; got {Py.Repr(head.ServerSideEncryptionKeyManagementServiceKeyId)}");
        Ensure(
            head.VersionId == completed.VersionId && head.VersionId is not null and not "null",
            $"a versioned bucket mints a real version id for a completed multipart upload; complete {Py.Repr(completed.VersionId)}, head {Py.Repr(head.VersionId)}");
        Ensure(
            head.Headers.ContentType == "binary/octet-stream",
            $"no content type was sent, so even a completed multipart upload defaults to binary/octet-stream; got {Py.Repr(head.Headers.ContentType)}");
        Ensure(head.Metadata.Count == 0, $"no user metadata was sent; got {Py.Repr(head.Metadata.Keys.ToList())}");
    }
}
