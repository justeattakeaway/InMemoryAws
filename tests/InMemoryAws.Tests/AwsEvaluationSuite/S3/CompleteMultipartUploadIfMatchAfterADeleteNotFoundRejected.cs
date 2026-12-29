// Translated from behavioral/s3/check_complete_multipart_upload_if_match_after_a_delete_not_found_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-if-match-after-a-delete-not-found-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadIfMatchAfterADeleteNotFoundRejected
{


    /// <summary>
    /// An If-Match completion of a multipart upload whose key was deleted after the upload began
    /// is refused as not found and stores nothing; with the key intact the same completion replaces it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-if-match-after-a-delete-not-found-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ifm");

        const string keptKey = "batch/kept.dat", deletedKey = "batch/deleted.dat";
        var etags = new Dictionary<string, string>(StringComparer.Ordinal);
        var uploads = new Dictionary<string, (string UploadId, PartETag Part)>(StringComparer.Ordinal);
        foreach (var (role, key) in new[] { ("kept", keptKey), ("deleted", deletedKey) })
        {
            etags[key] = (await S3BucketCompare.Put(s3, bucket, key, Encoding.UTF8.GetBytes($"{role} v1"))).ETag;
            var upload = await S3Fidelity.StartUpload(ctx, s3, bucket, key);
            Ensure(upload?.Length is > 0 and <= 1024, $"initiating the upload of {Py.Repr(key)} returned an upload id of {upload?.Length ?? 0} chars");
            uploads[key] = (upload!, S3Fidelity.Part(1, await S3Fidelity.UploadPartETag(s3, bucket, key, upload!, 1, Encoding.UTF8.GetBytes($"{role} v2"))));
        }

        Task<CompleteMultipartUploadResponse> CompleteIfUnchanged(string key) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploads[key].UploadId,
            IfMatch = etags[key],
            PartETags = [uploads[key].Part],
        });
        await CompleteIfUnchanged(keptKey);
        var body = await S3Fidelity.GetBytes(s3, bucket, keptKey);
        Ensure(body.AsSpan().SequenceEqual("kept v2"u8), $"the If-Match completion of an intact key stored {Py.Repr(body)}");

        await s3.DeleteObjectAsync(bucket, deletedKey);
        var got = await S3Fidelity.ErrorPair(() => CompleteIfUnchanged(deletedKey), "the request should have been refused but returned a response");
        var expected = ("NoSuchKey", "The specified key does not exist.");
        Ensure(got == expected, $"completing after the delete gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");
        var (versions, markers) = await S3ObjVerEstate.AllVersions(s3, bucket, deletedKey);
        var left = versions.Concat(markers).Count(v => v.Key == deletedKey);
        Ensure(left == 0, $"the refused completion left {left} version(s) under its key");
    }
}
