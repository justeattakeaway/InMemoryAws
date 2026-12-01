// Translated from behavioral/s3/check_abort_multipart_upload_initiated_time_mismatch_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.abort-multipart-upload-initiated-time-mismatch-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AbortMultipartUploadInitiatedTimeMismatchRejected
{
    // us-west-2 zone IDs serving S3 Express One Zone, from the guide's Endpoints table.
    private static readonly string[] Zones = ["usw2-az1", "usw2-az3", "usw2-az4"];

    private const string NotHeld = "At least one of the pre-conditions you specified did not hold";

    private const string NoUpload =
        "The specified multipart upload does not exist. The upload ID might be invalid, " +
        "or the multipart upload might have been aborted or completed.";

    /// <summary>
    /// On a directory bucket, AbortMultipartUpload with an If-Match-Initiated-Time other than the
    /// upload's start is refused 412 and leaves the upload usable; its real start time aborts it.
    /// </summary>
    [Test]
    [DisplayName("s3.abort-multipart-upload-initiated-time-mismatch-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.CreateDirectoryBucket(ctx, control, FidelityContext.UniqueName("sim2real-mpa-"), Zones);

        const string key = "staged/archive.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        // A directory bucket takes only a prefix that ends in its delimiter.
        var started = (await S3Fidelity.OpenUploads(s3, bucket, "staged/")).GetValueOrDefault(uploadId);
        Ensure(started is not null, $"the open upload lists Initiated as {Py.Repr(started)}");
        var wrong = started.Value + TimeSpan.FromHours(1);
        var got = await S3Fidelity.ClientError(
            () => s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = wrong }),
            "the request was expected to be refused, but it was accepted");
        Ensure(
            got == ("PreconditionFailed", NotHeld),
            $"an initiated time one hour off gave {S3Fidelity.Repr(got)}, expected ('PreconditionFailed', {Py.Repr(NotHeld)})");
        Ensure((await S3Fidelity.OpenUploads(s3, bucket, "staged/")).GetValueOrDefault(uploadId) == started, "the refused abort changed or ended the upload");

        var part = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, "still open"u8.ToArray());
        var parts = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [];
        Ensure(
            parts.Select(p => (p.PartNumber, p.ETag)).SequenceEqual([((int?)1, part)]),
            $"after the refused abort the upload lists parts {Py.Repr(parts.Select(p => p.PartNumber ?? 0).ToList())}, expected [1]");

        var done = await s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, IfMatchInitiatedTime = started.Value });
        Ensure((int)done.HttpStatusCode == 204, $"the abort naming the real start time answered {(int)done.HttpStatusCode}");
        Ensure(!(await S3Fidelity.OpenUploads(s3, bucket, "staged/")).ContainsKey(uploadId), "the aborted upload is still listed");
        var gone = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId }),
            "the request was expected to be refused, but it was accepted");
        Ensure(
            gone == ("NoSuchUpload", NoUpload),
            $"ListParts on the aborted upload gave {S3Fidelity.Repr(gone)}, expected ('NoSuchUpload', {Py.Repr(NoUpload)})");
    }
}
