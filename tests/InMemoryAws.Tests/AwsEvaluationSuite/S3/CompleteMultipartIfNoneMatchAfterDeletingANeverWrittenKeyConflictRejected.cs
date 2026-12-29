// Translated from behavioral/s3/check_complete_multipart_if_none_match_after_deleting_a_never_written_key_conflict_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-if-none-match-after-deleting-a-never-written-key-conflict-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartIfNoneMatchAfterDeletingANeverWrittenKeyConflictRejected
{
    private const string Check = "complete-multipart-if-none-match-after-deleting-a-never-written-key-conflict-rejected";
    private const string Conflict = "The conditional request cannot succeed due to a conflicting operation against this resource.";

    /// <summary><c>_begin(ctx, s3, bucket, key, data)</c>: starts an upload of the key holding one part of <paramref name="data"/>.</summary>
    private static async Task<(string UploadId, PartETag Part)> Begin(FidelityContext ctx, IAmazonS3 s3, string bucket, string key, byte[] data)
    {
        var uploadId = await S3Fidelity.StartUpload(ctx, s3, bucket, key);
        Ensure(!string.IsNullOrEmpty(uploadId), $"CreateMultipartUpload id {Py.Repr(uploadId)}");
        return (uploadId, S3Fidelity.Part(1, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, data)));
    }

    private static Task<CompleteMultipartUploadResponse> CompleteIfAbsent(IAmazonS3 s3, string bucket, string key, (string UploadId, PartETag Part) upload) =>
        s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = upload.UploadId,
            PartETags = [upload.Part],
            IfNoneMatch = "*",
        });

    /// <summary>
    /// DeleteObject on a key no object ever had, sent while an upload of that key is open, still
    /// makes its If-None-Match completion fail 409 ConditionalRequestConflict and write nothing;
    /// an identical upload with no delete in between completes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-if-none-match-after-deleting-a-never-written-key-conflict-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpu-absent-del-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        // Twin with no delete: the condition holds on a key that does not exist.
        const string twin = "intake/twin.csv";
        var twinUpload = await Begin(ctx, s3, bucket, twin, "twin,rows\n1,2\n"u8.ToArray());
        var twinDone = await CompleteIfAbsent(s3, bucket, twin, twinUpload);
        Ensure((int)twinDone.HttpStatusCode == 200, $"twin completion HTTP {(int)twinDone.HttpStatusCode}");

        const string key = "intake/target.csv";
        var upload = await Begin(ctx, s3, bucket, key, "target,rows\n3,4\n"u8.ToArray());
        var deleted = await s3.DeleteObjectAsync(bucket, key);
        Ensure((int)deleted.HttpStatusCode == 204, $"DeleteObject on the never-written key answered HTTP {(int)deleted.HttpStatusCode}");

        var got = await S3Fidelity.RefusalWithStatus(
            () => CompleteIfAbsent(s3, bucket, key, upload), "the call was expected to be refused but returned a response");
        Ensure(
            got == ("ConditionalRequestConflict", Conflict, 409),
            $"the completion after deleting a never-written key answered {S3Fidelity.Repr(got)}");

        var present = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(present.SequenceEqual([twin]), $"the bucket lists {Py.Repr(present)}, expected only the twin");
        var twinBody = await S3Fidelity.GetBytes(s3, bucket, twin);
        Ensure(twinBody.AsSpan().SequenceEqual("twin,rows\n1,2\n"u8), $"the twin object holds {Py.Repr(twinBody)}");
        var openIds = await S3Fidelity.OpenUploads(s3, bucket, key);
        Ensure(openIds.ContainsKey(upload.UploadId), $"the refused upload is no longer listed as open; open uploads: {openIds.Count}");
    }
}
