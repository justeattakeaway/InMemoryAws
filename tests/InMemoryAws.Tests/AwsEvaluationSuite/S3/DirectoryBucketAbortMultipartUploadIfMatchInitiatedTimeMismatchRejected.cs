// Translated from behavioral/s3/check_directory_bucket_abort_multipart_upload_if_match_initiated_time_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-abort-multipart-upload-if-match-initiated-time-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketAbortMultipartUploadIfMatchInitiatedTimeMismatchRejected
{
    private const string Precondition = "At least one of the pre-conditions you specified did not hold";

    private const string NoUpload =
        "The specified multipart upload does not exist. The upload ID might be invalid, " +
        "or the multipart upload might have been aborted or completed.";

    /// <summary>
    /// A directory-bucket AbortMultipartUpload whose x-amz-if-match-initiated-time is not the
    /// upload's Initiated time is refused with 412 and the upload takes parts; its own time aborts it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-abort-multipart-upload-if-match-initiated-time-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dab-", 6);
        const string key = "uploads/pending.bin";

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var started = await S3Fidelity.OpenUploads(s3, bucket);
        Ensure(started.ContainsKey(uploadId), $"the new upload is not listed; {started.Count} upload(s) listed");
        var initiated = started[uploadId]!.Value;

        var wrong = initiated - TimeSpan.FromHours(1);
        var got = await S3Fidelity.ClientError(
            () => s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = wrong }),
            "the call was expected to be refused but succeeded");
        Ensure(got == ("PreconditionFailed", Precondition), $"an abort conditioned on an initiated time an hour early gave {S3Fidelity.Repr(got)}");

        var part = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, "part body after a refused abort"u8.ToArray());
        Ensure(!string.IsNullOrEmpty(part), $"UploadPart after the refused abort returned {Py.Repr(part)}");
        Ensure((await S3Fidelity.OpenUploads(s3, bucket)).ContainsKey(uploadId), "the upload vanished after a refused abort");

        var status = (int)(await s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            IfMatchInitiatedTime = initiated,
        })).HttpStatusCode;
        Ensure(status == 204, $"an abort conditioned on the upload's own initiated time gave {status}");

        Ensure(!(await S3Fidelity.OpenUploads(s3, bucket)).ContainsKey(uploadId), "the aborted upload is still listed");
        var dead = await S3Fidelity.ClientError(
            () => S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 2, "late part"u8.ToArray()),
            "the call was expected to be refused but succeeded");
        Ensure(dead == ("NoSuchUpload", NoUpload), $"UploadPart on the aborted upload gave {S3Fidelity.Repr(dead)}");
    }
}
