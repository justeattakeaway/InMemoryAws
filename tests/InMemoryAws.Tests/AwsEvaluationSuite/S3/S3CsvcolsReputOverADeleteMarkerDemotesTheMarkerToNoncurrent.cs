// Translated from behavioral/s3/check_s3_csvcols_reput_over_a_delete_marker_demotes_the_marker_to_noncurrent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-reput-over-a-delete-marker-demotes-the-marker-to-noncurrent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsReputOverADeleteMarkerDemotesTheMarkerToNoncurrent
{
    /// <summary>
    /// Re-uploading a deleted CSV makes the new version IsLatest and leaves the delete marker listed as noncurrent.
    ///
    /// The key is downloadable again only if the marker stops being current; the history must still hold
    /// the marker and the original version, each with IsLatest false.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-reput-over-a-delete-marker-demotes-the-marker-to-noncurrent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var deleted = await s3.DeleteObjectAsync(bucket, SeedKey);
        Ensure(
            deleted.DeleteMarker == "true" && !string.IsNullOrEmpty(deleted.VersionId),
            $"an unversioned delete in a versioned bucket must mint a delete marker; got {Py.Repr((deleted.DeleteMarker, deleted.VersionId))}");
        var markerId = deleted.VersionId;

        var again = await PutCsv(s3, bucket, SecondBytes);
        Ensure(
            again.VersionId != first!.VersionId && again.VersionId != markerId,
            $"the re-upload must mint a new VersionId; got {Py.Repr(again.VersionId)}");

        var resp = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = SeedKey });
        var versions = resp.Versions.Where(v => v.IsDeleteMarker != true).Select(v => (v.VersionId, v.IsLatest, v.Size)).ToList();
        Ensure(
            Py.Equal(versions, new List<(string, bool?, long?)> { (again.VersionId, true, SecondBytes.Length), (first.VersionId, false, SeedBytes.Length) }),
            $"the re-upload must be the latest version above the original; got {Py.Repr(versions)}");
        var markers = resp.Versions.Where(v => v.IsDeleteMarker == true).Select(v => (v.VersionId, v.IsLatest)).ToList();
        Ensure(
            Py.Equal(markers, new List<(string, bool?)> { (markerId, false) }),
            $"the delete marker must stay in the history but no longer be latest; got {Py.Repr(markers)}");

        var (body, meta) = await GetBytes(s3, bucket, SeedKey);
        Ensure(
            body.AsSpan().SequenceEqual(SecondBytes) && meta.VersionId == again.VersionId,
            $"a plain GET must serve the re-uploaded CSV {Py.Repr(again.VersionId)}; got {body.Length} bytes "
            + $"of version {Py.Repr(meta.VersionId)}");
        var listed = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = SeedKey })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(listed.SequenceEqual([SeedKey]), $"the key must be listed as current again; ListObjectsV2 shows {Py.Repr(listed)}");
    }
}
