// Translated from behavioral/s3/check_put_object_annotation_on_delete_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-annotation-on-delete-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAnnotationOnDeleteMarkerVersionRejected
{
    private static readonly (string? Code, string? Message, int Status) MarkerRefusal =
        ("MethodNotAllowed", "The specified method is not allowed against this resource.", 405);

    /// <summary>
    /// Annotating a delete marker by its version id is refused 405 MethodNotAllowed, while the
    /// data version under the marker accepts the same annotation and lists it alone.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-annotation-on-delete-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dm-annot-");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        const string key = "media/clip-07.bin";
        var keptVersion = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0x00, 0x01, .. "frame"u8.ToArray()]) })).VersionId;
        var dropped = await s3.DeleteObjectAsync(bucket, key);
        Ensure(dropped.DeleteMarker == "true", $"the delete did not report a marker: {Py.Repr(dropped.DeleteMarker)}");
        var marker = dropped.VersionId;

        var accepted = await S3Fidelity.PutAnnotation(s3, bucket, key, "reviewer", "approved"u8.ToArray(), versionId: keptVersion);
        Ensure(accepted.ObjectVersionId == keptVersion, $"the annotation landed on a version other than the one addressed: {Py.Repr(accepted.ObjectVersionId)}");

        var got = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, "reviewer", "approved"u8.ToArray(), versionId: marker),
            "expected a refusal, the call returned normally");
        Ensure(got == MarkerRefusal, $"annotating the delete marker gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(MarkerRefusal)}");

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key, keptVersion);
        Ensure(names.SequenceEqual(["reviewer"]), $"the data version lists annotations {Py.Repr(names)}, expected ['reviewer']");

        var (payload, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "reviewer", versionId: keptVersion);
        Ensure(payload.SequenceEqual("approved"u8.ToArray()), $"the data version's annotation payload is {Py.Repr(payload)}");

        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        var latest = (listing.Versions ?? []).Where(v => v.IsDeleteMarker == true && v.IsLatest == true).ToList();
        Ensure(
            latest.Select(m => m.VersionId == marker).SequenceEqual([true]),
            $"the current entry for the key is not the original marker: {Py.Repr(latest.Select(m => m.VersionId).ToList())}");
    }
}
