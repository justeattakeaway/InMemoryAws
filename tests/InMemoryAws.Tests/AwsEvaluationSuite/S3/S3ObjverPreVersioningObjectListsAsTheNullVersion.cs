// Translated from behavioral/s3/check_s3_objver_pre_versioning_object_lists_as_the_null_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-pre-versioning-object-lists-as-the-null-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverPreVersioningObjectListsAsTheNullVersion
{
    /// <summary>
    /// An object written before versioning lists as version id "null", current, until it is demoted.
    ///
    /// An unversioned delete hides it behind a delete marker's own real id instead of destroying it:
    /// the marker becomes current and the null version stays readable by the literal VersionId "null".
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-pre-versioning-object-lists-as-the-null-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-null-", versioned: false);
        var pre = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream(ProdBody), ContentType = "text/plain" });
        Ensure(pre.VersionId is null, $"a put into a never-versioned bucket returns no VersionId; got {Py.Repr(pre.VersionId)}");
        // The .NET SDK reports an absent Status as "Off"; botocore leaves the key out, so the document is read.
        var status = await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "versioning");
        Ensure(!status.Contains("<Status>", StringComparison.Ordinal), $"a never-versioned bucket reports no Status; got {Py.Repr(status)}");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        var (versions, _) = await S3Fidelity.AllVersions(s3, bucket);
        var listed = versions.Select(v => (v.Key, v.VersionId, v.IsLatest, v.Size)).ToList();
        Ensure(
            listed.SequenceEqual([(ProdKey, "null", (bool?)true, (long?)ProdBody.Length)]),
            $"the pre-versioning object must list as the 'null' version, current; got {Py.Repr(listed)}");

        // An unversioned delete on a key whose only version IS "null" must mark it, not erase it.
        var deleted = await s3.DeleteObjectAsync(bucket, ProdKey);
        Ensure(
            deleted.DeleteMarker == "true",
            $"deleting the null version without a VersionId must place a marker; got {Py.Repr((deleted.DeleteMarker, deleted.VersionId))}");
        var markerVersion = deleted.VersionId;
        Ensure(
            markerVersion is not (null or "null"),
            $"the delete marker covering a null version must itself carry a real version id, not 'null'; got {Py.Repr(markerVersion)}");

        (versions, var markers) = await S3Fidelity.AllVersions(s3, bucket);
        var markerRows = markers.Select(m => (m.Key, m.VersionId, m.IsLatest)).ToList();
        Ensure(
            markerRows.SequenceEqual([(ProdKey, markerVersion, (bool?)true)]),
            $"the marker must be the sole, current entry for the key; got {Py.Repr(markerRows)}");
        var versionRows = versions.Select(v => (v.Key, v.VersionId, v.IsLatest)).ToList();
        Ensure(
            versionRows.SequenceEqual([(ProdKey, "null", (bool?)false)]),
            $"the null version must survive, demoted behind the marker; got {Py.Repr(versionRows)}");

        var error = await FidelityContext.CaptureError(() => S3Fidelity.GetObject(s3, bucket, ProdKey))
            ?? throw Fail("GetObject succeeded on a key hidden behind a delete marker");
        var got = S3Fidelity.Botocore(error);
        Ensure(
            got == ("NoSuchKey", "The specified key does not exist."),
            $"a plain GET of a key hidden behind a marker must 404 NoSuchKey with AWS's own message; got {Py.Repr(got)}");

        var surfaced = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, bucket, ProdKey, r => r.VersionId = "null"));
        Ensure(
            surfaced.AsSpan().SequenceEqual(ProdBody),
            "the marker must hide, not destroy, the null version: a VersionId-pinned GET must still "
            + "return the original pre-versioning bytes");
    }
}
