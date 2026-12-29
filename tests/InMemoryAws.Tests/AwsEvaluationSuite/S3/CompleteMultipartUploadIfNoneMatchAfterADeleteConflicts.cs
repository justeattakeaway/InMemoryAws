// Translated from behavioral/s3/check_complete_multipart_upload_if_none_match_after_a_delete_conflicts.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-if-none-match-after-a-delete-conflicts</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadIfNoneMatchAfterADeleteConflicts
{
    private static readonly (string? Code, string? Message, int Status) Conflict = (
        "ConditionalRequestConflict",
        "The conditional request cannot succeed due to a conflicting operation against this resource.",
        409);

    private static async Task<(string UploadId, PartETag Part)> OnePartUpload(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, byte[] data)
    {
        var upload = await S3Fidelity.StartUpload(ctx, s3, bucket, key);
        Ensure(upload?.Length is > 0 and <= 1024, $"initiating the upload of {Py.Repr(key)} returned an upload id of {upload?.Length ?? 0} chars");
        return (upload!, S3Fidelity.Part(1, await S3Fidelity.UploadPartETag(s3, bucket, key, upload!, 1, data)));
    }

    private static Task<CompleteMultipartUploadResponse> CompleteIfAbsent(IAmazonS3 s3, string bucket, string key, (string UploadId, PartETag Part) upload) =>
        s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = upload.UploadId,
            IfNoneMatch = "*",
            PartETags = [upload.Part],
        });

    /// <summary>
    /// A delete of the key while a multipart upload is open makes its If-None-Match completion
    /// conflict with 409 and write nothing, while a conditional PutObject retried after it succeeds.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-if-none-match-after-a-delete-conflicts")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cmpu");
        const string quiet = "reports/quiet.bin", contested = "reports/contested.bin";

        // Control: with nothing deleted under it, the conditional completion of an absent key writes it.
        await CompleteIfAbsent(s3, bucket, quiet, await OnePartUpload(ctx, s3, bucket, quiet, "quiet part"u8.ToArray()));
        var body = await S3Fidelity.GetBytes(s3, bucket, quiet);
        Ensure(body.AsSpan().SequenceEqual("quiet part"u8), $"the conditional completion stored {Py.Repr(body)}");

        await S3BucketCompare.Put(s3, bucket, contested, "original"u8.ToArray());
        var upload = await OnePartUpload(ctx, s3, bucket, contested, "multipart part"u8.ToArray());
        await s3.DeleteObjectAsync(bucket, contested);
        var status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, contested);
        Ensure(status == 404, $"after its delete the key answered HeadObject with {status}, not 404");

        var got = await S3Fidelity.RefusalWithStatus(
            () => CompleteIfAbsent(s3, bucket, contested, upload), "expected the request to be refused, it returned a response");
        Ensure(got == Conflict, $"completing after the delete gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Conflict)}");
        status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, contested);
        Ensure(status == 404, $"the conflicted completion left HeadObject answering {status}, not 404");

        await S3BucketCompare.Put(s3, bucket, contested, "retried"u8.ToArray(), r => r.IfNoneMatch = "*");
        var stored = await S3Fidelity.GetBytes(s3, bucket, contested);
        Ensure(stored.AsSpan().SequenceEqual("retried"u8), $"the retried conditional PutObject stored {Py.Repr(stored)}");
    }
}
