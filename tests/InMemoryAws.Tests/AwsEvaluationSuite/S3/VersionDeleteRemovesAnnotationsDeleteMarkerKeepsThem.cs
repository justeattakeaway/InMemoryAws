// Translated from behavioral/s3/check_version_delete_removes_annotations_delete_marker_keeps_them.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.version-delete-removes-annotations-delete-marker-keeps-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionDeleteRemovesAnnotationsDeleteMarkerKeepsThem
{
    private const string Check = "version-delete-removes-annotations-delete-marker-keeps-them";
    private const string Refused = "expected the call to be refused, but it succeeded";
    private static readonly (string? Code, string? Message) AnnotationMissing = ("NoSuchAnnotation", "The specified annotation does not exist.");
    private static readonly (string? Code, string? Message) VersionMissing = ("NoSuchVersion", "The specified version does not exist.");

    /// <summary>
    /// In a versioned bucket a plain DELETE leaves a delete marker and the version keeps its
    /// annotations, while deleting a version by its id removes the annotations with it: an object
    /// later written to that key starts with none.
    /// </summary>
    [Test]
    [DisplayName("s3.version-delete-removes-annotations-delete-marker-keeps-them")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annvdel-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        // A plain DELETE: the version underneath the marker keeps its annotation.
        const string keptKey = "ledger/kept.csv";
        var keptV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = keptKey, ContentBody = "id,amount\n1,10\n" })).VersionId;
        await S3Fidelity.PutAnnotation(s3, bucket, keptKey, "owner", "finance"u8.ToArray());
        var marker = await s3.DeleteObjectAsync(bucket, keptKey);
        Ensure(marker.DeleteMarker == "true", $"a plain DELETE answered {Py.Repr((marker.DeleteMarker, marker.VersionId))}, not a delete marker");
        var (under, _) = await S3Fidelity.ReadAnnotation(s3, bucket, keptKey, "owner", versionId: keptV);
        Ensure(under.SequenceEqual("finance"u8.ToArray()), "the version under the delete marker lost its annotation payload");
        var listed = await S3Fidelity.SortedAnnotationNames(s3, bucket, keptKey, keptV);
        Ensure(listed.SequenceEqual(["owner"]), $"the version under the delete marker lists {Py.Repr(listed)}, not ['owner']");

        // Removing the marker makes that version current again, annotation and all.
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = keptKey, VersionId = marker.VersionId });
        var (restoredPayload, restored) = await S3Fidelity.ReadAnnotation(s3, bucket, keptKey, "owner");
        Ensure(
            restored.ObjectVersionId == keptV,
            "after the delete marker was removed the annotation read resolved to a version other than the one written first");
        Ensure(restoredPayload.SequenceEqual("finance"u8.ToArray()), "the restored current version reads a different annotation payload than 'finance'");

        // A version-targeted DELETE: the version and its annotation are gone for good.
        const string goneKey = "ledger/purged.csv";
        var goneV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = goneKey, ContentBody = "id,amount\n2,20\n" })).VersionId;
        await S3Fidelity.PutAnnotation(s3, bucket, goneKey, "owner", "payroll"u8.ToArray());
        var before = await S3Fidelity.SortedAnnotationNames(s3, bucket, goneKey);
        Ensure(before.SequenceEqual(["owner"]), $"the annotated version lists {Py.Repr(before)} before its delete");
        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = goneKey, VersionId = goneV });

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.ReadAnnotation(s3, bucket, goneKey, "owner", versionId: goneV), Refused);
        Ensure(got == VersionMissing, $"reading the deleted version's annotation gave {S3Fidelity.Repr(got)}");
        var left = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = goneKey });
        var leftIds = (left.Versions ?? []).Select(v => v.VersionId).ToList();
        Ensure(leftIds.Count == 0, $"a version-targeted delete left {leftIds.Count} version(s) or marker(s)");

        var freshV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = goneKey, ContentBody = "id,amount\n3,30\n" })).VersionId;
        Ensure(freshV != goneV, "the rewritten key reused the deleted version id");
        var fresh = await S3Fidelity.SortedAnnotationNames(s3, bucket, goneKey);
        Ensure(fresh.Count == 0, $"a new object at the purged key inherited annotations {Py.Repr(fresh)}");
        got = await S3Fidelity.ErrorPair(() => S3Fidelity.GetAnnotation(s3, bucket, goneKey, "owner"), Refused);
        Ensure(got == AnnotationMissing, $"reading the purged annotation off the new object gave {S3Fidelity.Repr(got)}");

        // The other key's annotation is untouched by the purge.
        var still = await S3Fidelity.AnnotationPayload(s3, bucket, keptKey, "owner");
        Ensure(still.SequenceEqual("finance"u8.ToArray()), "purging one key's version changed another key's annotation");
    }
}
