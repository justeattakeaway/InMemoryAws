// Translated from behavioral/s3/check_s3_csv_delete_marker_hides_the_tag_set_and_get_tagging_by_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-delete-marker-hides-the-tag-set-and-get-tagging-by-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvDeleteMarkerHidesTheTagSetAndGetTaggingByMarkerVersionRejected
{
    /// <summary>
    /// Unlike GetObject's NoSuchKey, GetObjectTagging refuses a delete-marker-hidden key with 405
    /// MethodNotAllowed however it is addressed. Deleting the marker resurrects the original tag set.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-delete-marker-hides-the-tag-set-and-get-tagging-by-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-dm-");
        var v1 = (await S3CsvEstate.Seed(s3, bucket)).VersionId;
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = S3CsvEstate.Key, Tagging = new Tagging { TagSet = [new Tag { Key = "schema", Value = "people-v1" }] } });

        var ctl = await TagSet(s3, bucket, null);
        Ensure(
            Py.Equal(ctl, (TagSetWritten, v1)),
            $"positive control: the tag set must read back on version {Py.Repr(v1)} before the delete; got {Py.Repr(ctl)}");

        var deleted = await s3.DeleteObjectAsync(bucket, S3CsvEstate.Key);
        var marker = deleted.VersionId;
        Ensure(
            deleted.DeleteMarker == "true" && !string.IsNullOrEmpty(marker) && marker != v1,
            $"a versioned delete must return a new delete-marker version; got {Py.Repr((deleted.DeleteMarker, marker))}");

        // botocore keeps the error's headers and its other members (Method, ResourceType); the .NET SDK
        // doesn't, so each refusal is read from the SDK and again over raw HTTP.
        foreach (var versionId in new[] { null, marker })
        {
            var (code, status, message) = await S3Fidelity.BotoError(() => TagSet(s3, bucket, versionId));
            var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, S3CsvEstate.Key, versionId is null ? "tagging" : $"tagging&versionId={Uri.EscapeDataString(versionId)}");
            var got = (code, message, status, raw.Header("x-amz-delete-marker"), raw.Header("x-amz-version-id"));
            Ensure(
                got == ("MethodNotAllowed", MethodNotAllowedMessage, 405, "true", marker),
                versionId is null
                    ? "an unqualified GetObjectTagging on a key hidden by a delete marker must be 405 "
                      + $"MethodNotAllowed flagged as delete marker {Py.Repr(marker)} — unlike GetObject's NoSuchKey, "
                      + $"GetObjectTagging has no unversioned-key form of the refusal; got {Py.Repr(got)}"
                    : "GetObjectTagging addressed by the delete marker's own VersionId must answer identically "
                      + $"to the unqualified form; got {Py.Repr(got)}");
            var detail = (raw.Member("Method"), raw.Member("ResourceType"));
            Ensure(
                detail == ("GET", "DeleteMarker"),
                versionId is null
                    ? "the refusal must name the refused Method and the ResourceType DeleteMarker, the same "
                      + $"detail GetObject's own refusal carries; got {Py.Repr(detail)}"
                    : "the VersionId-addressed refusal must carry the same Method/ResourceType detail as the "
                      + $"unqualified one; got {Py.Repr(detail)}");
        }

        var kept = await TagSet(s3, bucket, v1);
        Ensure(Py.Equal(kept, (TagSetWritten, v1)), $"the original version's tag set must survive the delete; got {Py.Repr(kept)}");

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = S3CsvEstate.Key, VersionId = marker });
        var restored = await TagSet(s3, bucket, null);
        Ensure(
            Py.Equal(restored, (TagSetWritten, v1)),
            $"deleting the marker must resurrect the key with its original tag set on version {Py.Repr(v1)}; got {Py.Repr(restored)}");
    }

    private const string MethodNotAllowedMessage = "The specified method is not allowed against this resource.";

    /// <summary><c>_TAG_SET</c>, as <c>[(Key, Value)]</c>.</summary>
    private static readonly List<(string, string)> TagSetWritten = [("schema", "people-v1")];

    /// <summary><c>(resp["TagSet"], resp.get("VersionId"))</c> of a GetObjectTagging.</summary>
    private static async Task<(List<(string, string)> TagSet, string? VersionId)> TagSet(IAmazonS3 s3, string bucket, string? versionId)
    {
        var resp = await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = S3CsvEstate.Key, VersionId = versionId });
        return ([.. (resp.Tagging ?? []).Select(t => (t.Key, t.Value))], resp.VersionId);
    }
}
