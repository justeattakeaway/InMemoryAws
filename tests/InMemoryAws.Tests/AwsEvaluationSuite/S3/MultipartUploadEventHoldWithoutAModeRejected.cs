// Translated from behavioral/s3/check_multipart_upload_event_hold_without_a_mode_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-upload-event-hold-without-a-mode-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartUploadEventHoldWithoutAModeRejected
{
    private const string Check = "multipart-upload-event-hold-without-a-mode-rejected";
    private const string NeedsMode = "x-amz-object-lock-mode is required when x-amz-object-lock-event-hold is supplied.";

    /// <summary>
    /// CreateMultipartUpload refuses an Object Lock event hold given without a retention mode with
    /// InvalidRequest and opens no upload; the same hold with GOVERNANCE and a retain-until date starts.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CreateMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-upload-event-hold-without-a-mode-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-evhold-nomode-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string target = "staged/without-mode.bin";
        var (code, message) = await S3Fidelity.ClientError(
            () => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
            {
                BucketName = bucket,
                Key = target,
                ObjectLockEventHold = "ON",
                ObjectLockEventHoldDurationDays = 1,
            }),
            "the upload started instead of being refused");
        Ensure(code == "InvalidRequest", $"an event hold without a mode was refused with {Py.Repr(code)}");
        Ensure(message == NeedsMode, $"an event hold without a mode was refused with message {Py.Repr(message)}");
        var stray = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, target);
        Ensure(stray.Count == 0, $"the refused request left {stray.Count} open upload(s) on the key");

        var until = S3Fidelity.WholeSeconds(FidelityTime.UtcNow.UtcDateTime.AddDays(2).AddHours(1));
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = target,
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
            ObjectLockEventHold = "ON",
            ObjectLockEventHoldDurationDays = 1,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, target, uploadId));
        Ensure(!string.IsNullOrEmpty(uploadId), $"CreateMultipartUpload returned an upload id of {Py.Repr(uploadId)}");
        var listed = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, target);
        Ensure(listed.SequenceEqual([uploadId]), $"with a mode the upload should be the key's one open upload, found {listed.Count}");
    }
}
