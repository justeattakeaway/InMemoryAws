// Translated from behavioral/s3/check_upload_part_copy_foreign_expected_source_bucket_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-foreign-expected-source-bucket-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyForeignExpectedSourceBucketOwnerRejected
{
    private const string Check = "upload-part-copy-foreign-expected-source-bucket-owner-rejected";

    // A documentation account id: never the owner of the bucket this check creates.
    private const string OtherOwner = "111122223333";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// UploadPartCopy naming a source-bucket owner other than the real one is refused with 403 and
    /// registers no part; the same part copy naming the real owner completes into the right bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-foreign-expected-source-bucket-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-upc-owner-");

        var source = SourceBytes();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source.bin", InputStream = new MemoryStream(source) });

        const string key = "assembled.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        // Positive control: part 1 copies the whole source with the real owner named.
        var first = (await S3Fidelity.CopyPart(s3, bucket, key, uploadId, 1, "source.bin", r => r.ExpectedSourceBucketOwner = ctx.Account)).ETag;

        // Break one thing: part 2 names another account as the source owner.
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, key, uploadId, 2, "source.bin", r =>
            {
                r.FirstByte = 0;
                r.LastByte = 1023;
                r.ExpectedSourceBucketOwner = OtherOwner;
            }),
            "expected a refusal, but the call succeeded");
        Ensure(got == ("AccessDenied", "Access Denied"), $"a part copy expecting a foreign source owner answered {Py.Repr(got)}, not ('AccessDenied', 'Access Denied')");
        var parts = await S3Fidelity.PartNumbers(s3, bucket, key, uploadId);
        Ensure(parts is [1], $"after the refused part copy the upload lists parts {Py.Repr(parts)}, expected [1]");

        // Restore: the identical part copy naming the real owner succeeds.
        var second = (await S3Fidelity.CopyPart(s3, bucket, key, uploadId, 2, "source.bin", r =>
        {
            r.FirstByte = 0;
            r.LastByte = 1023;
            r.ExpectedSourceBucketOwner = ctx.Account;
        })).ETag;
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [S3Fidelity.Part(1, first), S3Fidelity.Part(2, second)],
        });
        using var read = await s3.GetObjectAsync(bucket, key);
        var body = await S3Fidelity.ReadBody(read);
        byte[] want = [.. source, .. source.AsSpan(0, 1024)];
        Ensure(body.Length == want.Length, $"the assembled object is {body.Length} bytes, expected {want.Length}");
        Ensure(
            SHA256.HashData(body).AsSpan().SequenceEqual(SHA256.HashData(want)),
            "the assembled object's bytes differ from the source followed by its first 1024 bytes");
    }

    /// <summary><c>_source_bytes()</c>: five MiB of deterministic, non-repeating content, the minimum size of a non-final part.</summary>
    private static byte[] SourceBytes()
    {
        var block = SHA256.HashData("part-copy source"u8);
        var output = new MemoryStream();
        while (output.Length < 5 * Mib)
        {
            block = SHA256.HashData(block);
            output.Write(block);
        }

        return output.ToArray()[..(5 * Mib)];
    }
}
