// Translated from behavioral/s3/check_upload_part_copy_foreign_expected_source_owner_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-foreign-expected-source-owner-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyForeignExpectedSourceOwnerRejected
{
    private const string Check = "upload-part-copy-foreign-expected-source-owner-rejected";
    private static readonly byte[] Seed = S3Fidelity.RepeatText("part source owned by the caller\n", 64);

    /// <summary>
    /// UploadPartCopy whose ExpectedSourceBucketOwner is not the source bucket's owner is refused
    /// with 403 AccessDenied and adds no part; with the real owner the part lands and assembles.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-foreign-expected-source-owner-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-upcowner-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "seed.dat", InputStream = new MemoryStream(Seed) });
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, "assembled.dat")).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, "assembled.dat", uploadId));
        const string otherOwner = "111122223333"; // the documentation placeholder account

        var refused = await S3Fidelity.BotoError(
            () => S3Fidelity.CopyPart(s3, bucket, "assembled.dat", uploadId, 1, "seed.dat", r => r.ExpectedSourceBucketOwner = otherOwner),
            "the call should have been refused");
        var shape = (refused.Code, refused.Message, refused.Status);
        Ensure(
            shape == ("AccessDenied", "Access Denied", 403),
            $"a part copy expecting another account to own the source answered {Py.Repr(shape)}, expected ('AccessDenied', 'Access Denied', 403)");
        var afterRefusal = await S3Fidelity.PartNumbers(s3, bucket, "assembled.dat", uploadId);
        Ensure(afterRefusal.Count == 0, $"the refused part copy left parts {Py.Repr(afterRefusal)} on the upload");

        var etag = (await S3Fidelity.CopyPart(s3, bucket, "assembled.dat", uploadId, 1, "seed.dat", r => r.ExpectedSourceBucketOwner = ctx.Account)).ETag;
        var afterCopy = await S3Fidelity.PartNumbers(s3, bucket, "assembled.dat", uploadId);
        Ensure(afterCopy is [1], $"after the allowed part copy the upload lists parts {Py.Repr(afterCopy)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = "assembled.dat", UploadId = uploadId, PartETags = [S3Fidelity.Part(1, etag)] });
        using var read = await s3.GetObjectAsync(bucket, "assembled.dat");
        var body = await S3Fidelity.ReadBody(read);
        Ensure(body.AsSpan().SequenceEqual(Seed), $"the assembled object holds {body.Length} bytes, expected the {Seed.Length}-byte seed");
    }
}
