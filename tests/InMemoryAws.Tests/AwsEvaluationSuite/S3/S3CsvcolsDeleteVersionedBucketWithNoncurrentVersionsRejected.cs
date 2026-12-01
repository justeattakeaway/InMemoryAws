// Translated from behavioral/s3/check_s3_csvcols_delete_versioned_bucket_with_noncurrent_versions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-delete-versioned-bucket-with-noncurrent-versions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsDeleteVersionedBucketWithNoncurrentVersionsRejected
{
    private const string Check = "s3-csvcols-delete-versioned-bucket-with-noncurrent-versions-rejected";

    /// <summary>
    /// Deleting a key's delete marker un-deletes it: the key reappears in ListObjectsV2 with its
    /// original bytes, and DeleteBucket keeps refusing BucketNotEmpty for that reason alone — distinct
    /// from the noncurrent-only refusal that holds before the marker is touched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-delete-versioned-bucket-with-noncurrent-versions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, tags: [("sim2real:managed", "true"), ("sim2real:check", Check)]);

        var marker = await s3.DeleteObjectAsync(bucket, SeedKey);
        Ensure(marker.DeleteMarker == "true", $"deleting the only key must lay a delete marker; got {Py.Repr((marker.DeleteMarker, marker.VersionId))}");
        var markerVersion = marker.VersionId;
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(listed == 0, $"after the delete marker the current listing is empty; KeyCount was {Py.Repr(listed)}");

        var got = await CodeMessage(() => s3.DeleteBucketAsync(bucket));
        Ensure(
            got == BucketNotEmpty,
            "one noncurrent version plus its delete marker must block DeleteBucket with AWS's exact "
            + $"BucketNotEmpty message; got {Py.Repr(got)}");

        // Remove ONLY the delete marker: the underlying version becomes current again.
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = SeedKey, VersionId = markerVersion });
        var restored = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(restored.KeyCount == 1, $"removing the delete marker must restore the key to the current listing; got KeyCount {Py.Repr(restored.KeyCount)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, SeedKey);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), "the restored current version must be the seed's exact bytes");

        got = await CodeMessage(() => s3.DeleteBucketAsync(bucket));
        Ensure(
            got == BucketNotEmpty,
            "a bucket holding a CURRENT object — the marker gone, not the noncurrent history — must "
            + $"still refuse DeleteBucket with the same exact message; got {Py.Repr(got)}");

        // Positive control: deleting the now-current version empties the bucket and the delete succeeds.
        var page = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var objs = page.Versions.Where(v => v.IsDeleteMarker != true).Select(v => new KeyVersion { Key = v.Key, VersionId = v.VersionId }).ToList();
        Ensure(objs.Count == 1, $"exactly the restored version must remain; got {Py.Repr(objs.Select(o => (o.Key, o.VersionId)))}");
        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = objs });
        var gone = await s3.DeleteBucketAsync(bucket);
        var status = (int)gone.HttpStatusCode;
        Ensure(status == 204, $"positive control: DeleteBucket on the truly emptied bucket answered HTTP {status}");

        got = await CodeMessage(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }));
        Ensure(got == NoSuchBucket, $"the deleted bucket must answer NoSuchBucket to a further read; got {Py.Repr(got)}");
    }

    private static readonly (string? Code, string? Message) BucketNotEmpty =
        ("BucketNotEmpty", "The bucket you tried to delete is not empty. You must delete all versions in the bucket.");

    private static readonly (string? Code, string? Message) NoSuchBucket = ("NoSuchBucket", "The specified bucket does not exist");

    /// <summary><c>_error(fn)</c>: (code, message) of the refusal; a success fails the check.</summary>
    private static async Task<(string? Code, string? Message)> CodeMessage(Func<Task> call)
    {
        var error = await S3Fidelity.Error(call, "the call succeeded; real AWS rejects it, so there is no error to read");
        return (error.Code, error.Message);
    }
}
