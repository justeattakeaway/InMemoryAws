// Translated from behavioral/s3/check_delete_marker_hides_a_subdirectory_only_from_the_current_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-marker-hides-a-subdirectory-only-from-the-current-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteMarkerHidesASubdirectoryOnlyFromTheCurrentListing
{
    private const string EstateKey = "documents/sample.txt";

    private static readonly byte[] EstateBody = "Hello world!!."u8.ToArray();

    /// <summary>
    /// On a versioned bucket, a DeleteObject writes a delete marker instead of removing anything.
    /// documents/ drops out of the current-version listing but survives in ListObjectVersions until
    /// the marker itself is deleted, which restores the subdirectory to the current listing.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-marker-hides-a-subdirectory-only-from-the-current-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-", s3);
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = EstateKey, InputStream = new MemoryStream(EstateBody) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "media/a.jpg", ContentBody = "jpeg" });
        Ensure(!string.IsNullOrEmpty(put.VersionId), "a put on a versioned bucket returned no VersionId");

        var before = Prefixes(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" }));
        Ensure(before.SequenceEqual(["documents/", "media/"]), $"before delete: {Py.Repr(before)}");

        var deleted = await s3.DeleteObjectAsync(bucket, EstateKey);
        Ensure(
            deleted.DeleteMarker == "true",
            $"an unversioned-id delete on a versioned bucket must write a delete marker; got {{'DeleteMarker': {Py.Repr(deleted.DeleteMarker)}, 'VersionId': {Py.Repr(deleted.VersionId)}}}");

        var current = Prefixes(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" }));
        Ensure(
            current.SequenceEqual(["media/"]),
            $"with its only object behind a delete marker, documents/ must vanish from the current listing; got {Py.Repr(current)}");

        var versions = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Delimiter = "/" })).CommonPrefixes ?? [];
        Ensure(
            versions.SequenceEqual(["documents/", "media/"]),
            $"ListObjectVersions must still report documents/ (a version and a marker live there); got {Py.Repr(versions)}");
        var chain = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = "documents/" })).Versions ?? [];
        var vers = chain.Where(v => v.IsDeleteMarker != true).Select(v => (v.Key, v.VersionId, v.IsLatest)).ToList();
        var marks = chain.Where(v => v.IsDeleteMarker == true).Select(v => (v.Key, v.IsLatest)).ToList();
        Ensure(
            vers.SequenceEqual([(EstateKey, put.VersionId, (bool?)false)]),
            $"the original version must survive as noncurrent; got [{string.Join(", ", vers.Select(v => $"({Py.Repr(v.Key)}, {Py.Repr(v.VersionId)}, {Py.Repr(v.IsLatest)})"))}]");
        Ensure(
            marks.SequenceEqual([(EstateKey, (bool?)true)]),
            $"the delete marker must be the latest; got [{string.Join(", ", marks.Select(m => $"({Py.Repr(m.Key)}, {Py.Repr(m.IsLatest)})"))}]");

        // Repair: removing the marker restores the original version and the subdirectory with it.
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = EstateKey, VersionId = deleted.VersionId });
        var restored = Prefixes(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" }));
        Ensure(restored.SequenceEqual(["documents/", "media/"]), $"deleting the marker must bring documents/ back; got {Py.Repr(restored)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, EstateKey);
        Ensure(body.SequenceEqual(EstateBody), $"the restored object holds {Py.Repr(body)}, expected {Py.Repr(EstateBody)}");
    }

    /// <summary>The CommonPrefixes of one listing page, in the order the service returned them.</summary>
    private static List<string> Prefixes(ListObjectsV2Response response) => [.. response.CommonPrefixes ?? []];
}
