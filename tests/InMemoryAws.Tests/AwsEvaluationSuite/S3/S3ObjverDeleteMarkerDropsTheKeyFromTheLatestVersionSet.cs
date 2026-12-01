// Translated from behavioral/s3/check_s3_objver_delete_marker_drops_the_key_from_the_latest_version_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-delete-marker-drops-the-key-from-the-latest-version-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverDeleteMarkerDropsTheKeyFromTheLatestVersionSet
{
    /// <summary>
    /// A delete marker is the newest event yet not an "object": a `Versions[?IsLatest]` filter skips it.
    ///
    /// So the deleted key drops out, and the most recently modified live object is the one written earlier.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-delete-marker-drops-the-key-from-the-latest-version-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dm-", tags: [("sim2real-behav", "true")]);
        var puts = await SeedEstate(ctx, bucket);
        var gone = await s3.DeleteObjectAsync(bucket, ArchiveKey);
        Ensure(
            gone.DeleteMarker == "true" && !string.IsNullOrEmpty(gone.VersionId),
            "an unversioned delete on a versioned bucket must report DeleteMarker=true with the marker's "
            + $"version id; got {Py.Repr((gone.DeleteMarker, gone.VersionId))}");

        var (versions, markers) = await S3Fidelity.AllVersions(s3, bucket);
        var markerRows = markers.Select(m => (m.Key, m.VersionId, m.IsLatest)).ToList();
        Ensure(
            Py.Equal(markerRows, new List<(string, string, bool?)> { (ArchiveKey, gone.VersionId, true) }),
            $"the listing must carry exactly the one marker, flagged IsLatest; got {Py.Repr(markerRows)}");
        var flags = versions.Select(v => (v.Key, v.VersionId, v.IsLatest)).OrderBy(f => f.Key, StringComparer.Ordinal).ThenBy(f => f.VersionId, StringComparer.Ordinal).ToList();
        var want = new List<(string Key, string VersionId, bool? IsLatest)> { (ArchiveKey, puts.Archive.VersionId, false), (ProdKey, puts.Prod.VersionId, true) }
            .OrderBy(f => f.Key, StringComparer.Ordinal).ThenBy(f => f.VersionId, StringComparer.Ordinal).ToList();
        Ensure(
            Py.Equal(flags, want),
            "the deleted key's version must survive as NONCURRENT and prod_data.txt stay current; got "
            + Py.Repr(flags));
        var current = versions.Where(v => v.IsLatest == true).ToList();
        var newest = current.MaxBy(v => v.LastModified)!;
        Ensure(
            newest.Key == ProdKey,
            "with archive_data.txt behind a delete marker, the most recently modified live object is "
            + $"prod_data.txt; the derivation picked {Py.Repr(newest.Key)}");
    }
}
