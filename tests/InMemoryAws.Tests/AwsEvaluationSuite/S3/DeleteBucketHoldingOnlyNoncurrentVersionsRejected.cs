// Translated from behavioral/s3/check_delete_bucket_holding_only_noncurrent_versions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-bucket-holding-only-noncurrent-versions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteBucketHoldingOnlyNoncurrentVersionsRejected
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string BucketNotEmptyMessage = "The bucket you tried to delete is not empty. You must delete all versions in the bucket.";

    /// <summary>
    /// A versioned bucket whose ListObjectsV2 is empty still fails DeleteBucket with BucketNotEmpty
    /// while a noncurrent version and a delete marker remain; once both are deleted it succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-bucket-holding-only-noncurrent-versions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "documents/sample.txt", ContentBody = "Hello world!!." });
        await s3.DeleteObjectAsync(bucket, "documents/sample.txt");
        var listing = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(listing.KeyCount == 0, $"the current-version view should be empty; KeyCount={Py.Repr(listing.KeyCount)}");

        var (code, message) = await S3Fidelity.ErrorPair(() => s3.DeleteBucketAsync(bucket), "the call succeeded; real AWS rejects it, so there is no error to read");
        Ensure(code == "BucketNotEmpty", $"DeleteBucket on a bucket holding a noncurrent version and a delete marker raised {Py.Repr(code)}, expected BucketNotEmpty");
        Ensure(message == BucketNotEmptyMessage, $"the BucketNotEmpty refusal must carry the exact message {Py.Repr(BucketNotEmptyMessage)}; got {Py.Repr(message)}");

        var chain = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var entries = chain.Versions ?? [];
        Ensure(entries.Count == 2, $"the refused delete must leave the version and the marker; found {entries.Count}");
        var resp = await s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. entries.Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId })],
        });
        Ensure((resp.DeleteErrors ?? []).Count == 0, $"DeleteObjects reported per-key errors {Py.Repr((resp.DeleteErrors ?? []).Select(e => (object?)e.Code).ToList())}");
        var gone = await s3.DeleteBucketAsync(bucket);
        Ensure(gone.HttpStatusCode == HttpStatusCode.NoContent, $"positive control: DeleteBucket on the emptied bucket answered HTTP {(int)gone.HttpStatusCode}");
    }
}
