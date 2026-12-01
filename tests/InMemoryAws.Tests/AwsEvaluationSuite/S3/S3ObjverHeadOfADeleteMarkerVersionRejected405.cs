// Translated from behavioral/s3/check_s3_objver_head_of_a_delete_marker_version_rejected_405.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-head-of-a-delete-marker-version-rejected-405</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverHeadOfADeleteMarkerVersionRejected405
{
    /// <summary>
    /// HeadObject on a delete marker's version id is a bodiless 405 for every stacked marker on a
    /// key, not just the latest, and each echoes its own id in x-amz-version-id, not the latest one's.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-head-of-a-delete-marker-version-rejected-405")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dmhead-");
        var puts = await SeedEstate(ctx, bucket);
        var olderMarker = (await s3.DeleteObjectAsync(bucket, ArchiveKey)).VersionId;
        var latestMarker = (await s3.DeleteObjectAsync(bucket, ArchiveKey)).VersionId;
        Ensure(latestMarker != olderMarker, $"a second unversioned delete must mint its own marker id, got {Py.Repr(latestMarker)} twice");

        var markersResp = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = ArchiveKey });
        var isLatest = (markersResp.Versions ?? []).Where(v => v.IsDeleteMarker == true).ToDictionary(m => m.VersionId, m => m.IsLatest, StringComparer.Ordinal);
        Ensure(
            Py.Equal(isLatest, new Dictionary<string, bool?> { [olderMarker] = false, [latestMarker] = true }),
            $"expected exactly the two stacked markers, newest latest; got {Py.Repr(isLatest)}");

        foreach (var marker in new[] { olderMarker, latestMarker })
        {
            var (code, status, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, ArchiveKey, r => r.VersionId = marker));
            Ensure((code, status) == ("405", 405), $"HEAD on marker {Py.Repr(marker)} must be a bodiless 405; got {Py.Repr((code, status))}");
            var hdrs = MarkerHeaders(await S3Fidelity.RawObject(ctx, HttpMethod.Head, bucket, ArchiveKey, $"versionId={Uri.EscapeDataString(marker)}"));
            Ensure(hdrs.GetValueOrDefault("x-amz-delete-marker") == "true", $"headers were {Py.Repr(hdrs)}");
            Ensure(
                hdrs.GetValueOrDefault("x-amz-version-id") == marker,
                $"the 405 must echo the ADDRESSED marker {Py.Repr(marker)}, not some other one; got {Py.Repr(hdrs.GetValueOrDefault("x-amz-version-id"))}");
        }

        var head = await S3Fidelity.HeadObject(s3, bucket, ArchiveKey, r => r.VersionId = puts.Archive.VersionId);
        Ensure(head.ContentLength == ArchiveBody.Length, $"positive control: the real version heads with its size; got {Py.Repr(head.ContentLength)}");
    }
}
