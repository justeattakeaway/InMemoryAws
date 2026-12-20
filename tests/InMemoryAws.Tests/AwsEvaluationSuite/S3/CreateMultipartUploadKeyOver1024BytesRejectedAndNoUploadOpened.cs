// Translated from behavioral/s3/check_create_multipart_upload_key_over_1024_bytes_rejected_and_no_upload_opened.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-key-over-1024-bytes-rejected-and-no-upload-opened</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadKeyOver1024BytesRejectedAndNoUploadOpened
{
    private const int KeyBytes = 1024;

    /// <summary>
    /// CreateMultipartUpload takes a key of exactly 1024 UTF-8 bytes and completes it into a
    /// readable object; a 1025-byte key is KeyTooLongError and opens no upload.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-key-over-1024-bytes-rejected-and-no-upload-opened")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpukey-");

        // A two-byte character in the key proves the limit is counted in bytes.
        var longest = "é" + new string('k', KeyBytes - 2);
        Ensure(Encoding.UTF8.GetByteCount(longest) == KeyBytes, "control key is not 1024 bytes");
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = longest })).UploadId;
        var data = "bytes stored under the longest legal key\n"u8.ToArray();
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, longest, upload, 1, data);
        await S3Fidelity.Complete(s3, bucket, longest, upload, new PartETag(1, etag));
        var read = await S3Fidelity.GetBytes(s3, bucket, longest);
        Ensure(read.SequenceEqual(data), $"the 1024-byte key read back {read.Length} bytes, not the uploaded part");

        var tooLong = "é" + new string('k', KeyBytes - 1);
        Ensure(Encoding.UTF8.GetByteCount(tooLong) == KeyBytes + 1, "refused key is not 1025 bytes");
        var got = await S3Fidelity.ErrorPair(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = tooLong }),
            "expected the request to be rejected; it returned a response");
        Ensure(got == ("KeyTooLongError", "Your key is too long"), $"a 1025-byte key drew {S3Fidelity.Repr(got)}, expected KeyTooLongError 'Your key is too long'");

        var openKeys = await S3Fidelity.OpenUploadKeys(s3, bucket);
        Ensure(openKeys.Count == 0, $"{openKeys.Count} upload(s) remain open after the refusal");
        var stored = await S3CoreFidelity.ListAllKeys(s3, bucket);
        Ensure(
            stored.SequenceEqual([longest]),
            $"bucket holds {stored.Count} object(s) with key lengths {Py.Repr(stored.Select(k => Encoding.UTF8.GetByteCount(k)).ToList())}, expected one 1024-byte key");
    }
}
