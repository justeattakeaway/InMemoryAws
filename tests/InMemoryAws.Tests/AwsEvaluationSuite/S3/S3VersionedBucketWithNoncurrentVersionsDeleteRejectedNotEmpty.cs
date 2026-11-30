// Translated from behavioral/s3/check_s3_versioned_bucket_with_noncurrent_versions_delete_rejected_not_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-versioned-bucket-with-noncurrent-versions-delete-rejected-not-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3VersionedBucketWithNoncurrentVersionsDeleteRejectedNotEmpty
{
    private const string Check = "s3-versioned-bucket-with-noncurrent-versions-delete-rejected-not-empty";
    private const string Unexpected = "the call succeeded; real AWS rejects it, so there is no error to read";

    /// <summary>AWS's own exact (code, message) for each refusal this check exercises.</summary>
    private static readonly (string, string) BucketNotEmpty =
        ("BucketNotEmpty", "The bucket you tried to delete is not empty. You must delete all versions in the bucket.");

    private static readonly (string, string) NoSuchBucket = ("NoSuchBucket", "The specified bucket does not exist");

    /// <summary>
    /// A versioned bucket refuses DeleteBucket with BucketNotEmpty while any noncurrent version or
    /// delete marker remains, even though the current listing is empty; purging only one of two keys'
    /// remnants still leaves it refused, and purging every version and marker then lets it succeed.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-versioned-bucket-with-noncurrent-versions-delete-rejected-not-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-nonempty-", tags: [("sim2real:managed", "true"), ("sim2real:check", Check)]);
        var (key1, key2) = (Dir1 + Leaf, Dir2 + Leaf);
        await Put(s3, bucket, key1, Body);
        await Put(s3, bucket, key2, Body);
        foreach (var key in new[] { key1, key2 })
        {
            var marker = await s3.DeleteObjectAsync(bucket, key);
            Ensure(
                marker.DeleteMarker == "true",
                $"deleting {Py.Repr(key)} without a version id in a versioned bucket must create a delete marker; got DeleteMarker={Py.Repr(marker.DeleteMarker)}");
        }

        Ensure((await ListAll(s3, bucket)).Count == 0, "the current listing must be empty after both deletes");

        var got = await S3Fidelity.ClientError(() => s3.DeleteBucketAsync(bucket), Unexpected);
        Ensure(
            got == BucketNotEmpty,
            $"both keys' noncurrent version and delete marker remain, so DeleteBucket must fail with AWS's exact BucketNotEmpty message; got {Py.Repr(got)}");

        var allLeft = await VersionsAndMarkers(s3, bucket);
        var left1 = allLeft.Where(e => e.Key == key1).ToList();
        var left2 = allLeft.Where(e => e.Key == key2).ToList();
        Ensure(left1.Count == 2 && left2.Count == 2, $"each key must leave one version and one delete marker; got {Py.Repr(allLeft)}");

        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. left1.Select(e => new KeyVersion { Key = e.Key, VersionId = e.VersionId })] });
        got = await S3Fidelity.ClientError(() => s3.DeleteBucketAsync(bucket), Unexpected);
        Ensure(
            got == BucketNotEmpty,
            $"purging only {Py.Repr(key1)}'s remnants leaves {Py.Repr(key2)}'s version and delete marker behind, so DeleteBucket must still fail with AWS's exact BucketNotEmpty message; got {Py.Repr(got)}");
        var stillLeft = await VersionsAndMarkers(s3, bucket);
        Ensure(stillLeft.ToHashSet().SetEquals(left2), $"only {Py.Repr(key2)}'s version and delete marker should remain; got {Py.Repr(stillLeft)}");

        await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. left2.Select(e => new KeyVersion { Key = e.Key, VersionId = e.VersionId })] });
        var gone = await s3.DeleteBucketAsync(bucket);
        Ensure(
            gone.HttpStatusCode == HttpStatusCode.NoContent,
            $"positive control: DeleteBucket on the fully emptied bucket answered HTTP {(int)gone.HttpStatusCode}");

        got = await S3Fidelity.ClientError(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }), Unexpected);
        Ensure(
            got == NoSuchBucket,
            $"after the bucket is deleted, ListObjectVersions must fail with AWS's exact NoSuchBucket message; got {Py.Repr(got)}");
    }

    /// <summary><c>_versions_and_markers(s3, bucket)</c>: every (Key, VersionId) of a version or a delete marker, every page.</summary>
    private static async Task<List<(string Key, string VersionId)>> VersionsAndMarkers(IAmazonS3 s3, string bucket)
    {
        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        return [.. versions.Concat(markers).Select(v => (v.Key, v.VersionId))];
    }
}
