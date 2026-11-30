// Translated from behavioral/s3/check_complete_multipart_upload_sha512_undeclared_at_create_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-sha512-undeclared-at-create-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadSha512UndeclaredAtCreateRejected
{
    private const string Check = "complete-multipart-upload-sha512-undeclared-at-create-rejected";

    /// <summary>
    /// CompleteMultipartUpload carrying a SHA512 the upload never declared at create is refused
    /// InvalidRequest and creates no object; the same completion without it then lands the bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-sha512-undeclared-at-create-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Only the checksums this check names are sent; none is added on its behalf.
        var s3 = ctx.S3Client(requestChecksumCalculation: RequestChecksumCalculation.WHEN_REQUIRED);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-s512-");
        const string key = "exports/batch.csv";
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key });
        var uploadId = started.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            started.ChecksumAlgorithm is null,
            $"an upload created without an algorithm reports ChecksumAlgorithm {Py.Repr(started.ChecksumAlgorithm?.Value)}");

        // random.Random(CHECK).randbytes(4096): the check only needs bytes it knows.
        var body = S3Fidelity.RandomBytes(4096);
        var part = await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = 1, InputStream = new MemoryStream(body) });
        Ensure(part.ETag == $"\"{S3Fidelity.Md5Hex(body)}\"", $"part ETag {Py.Repr(part.ETag)} is not its MD5");
        var sha512 = Convert.ToBase64String(SHA512.HashData(body));
        var got = await S3Fidelity.ErrorWithStatus(
            () => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartETags = [S3Fidelity.Part(1, part.ETag)],
                ChecksumSHA512 = sha512,
            }),
            "S3 completed the upload despite the undeclared SHA512");
        var want = ("InvalidRequest", "Checksum Type mismatch occurred, expected checksum Type: null, actual checksum Type: sha512", 400);
        Ensure(
            (got.Code, got.Message, got.Status) == want,
            $"CompleteMultipartUpload with an undeclared SHA512: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr((got.Code, got.Message, got.Status))}");

        var leaked = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        Ensure(leaked.Error is not null, $"the refused completion created an object of {leaked.Response?.ContentLength} bytes");
        var code = S3Fidelity.Botocore(leaked.Error).Code;
        Ensure(code == "404", $"HeadObject after the refused completion: expected '404', got {Py.Repr(code)}");
        var listed = (await S3Fidelity.ListedParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).ToList();
        Ensure(listed.SequenceEqual([1]), $"the upload should still hold part 1 after the refusal, ListParts shows {Py.Repr(listed)}");

        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, part.ETag));
        var expectedEtag = $"\"{S3Fidelity.Md5Hex(S3Fidelity.Md5(body))}-1\"";
        Ensure(done.ETag == expectedEtag, $"completed ETag {Py.Repr(done.ETag)}, expected {Py.Repr(expectedEtag)}");
        Ensure(done.ChecksumSHA512 is null, $"the completion sent without a checksum reports SHA512 {Py.Repr(done.ChecksumSHA512)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(data.AsSpan().SequenceEqual(body), $"object reads {data.Length} bytes, expected the {body.Length} uploaded");
        var stored = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            stored.ChecksumSHA512 is null,
            $"HeadObject with checksum mode on reports SHA512 {Py.Repr(stored.ChecksumSHA512)} (checksum type {Py.Repr(stored.ChecksumType?.Value)}) for an object completed without one");
    }
}
