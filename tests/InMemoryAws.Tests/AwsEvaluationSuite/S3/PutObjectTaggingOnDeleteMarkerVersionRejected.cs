// Translated from behavioral/s3/check_put_object_tagging_on_delete_marker_version_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-on-delete-marker-version-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingOnDeleteMarkerVersionRejected
{
    private static readonly (string? Code, string? Message, int Status) NotAllowed =
        ("MethodNotAllowed", "The specified method is not allowed against this resource.", 405);

    /// <summary>
    /// Tagging a delete marker by its version id is refused 405 MethodNotAllowed and leaves the
    /// marker current, while tagging the hidden data version beneath it succeeds and reads back.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-on-delete-marker-version-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dm-tag-");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");

        const string key = "ledger/2024.txt";
        var dataVersion = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "opening balance 100" })).VersionId;
        var removal = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key });
        Ensure(removal.DeleteMarker == "true", $"an unversioned delete did not mint a marker: DeleteMarker={Py.Repr(removal.DeleteMarker)}, VersionId={Py.Repr(removal.VersionId)}");
        var markerVersion = removal.VersionId;
        Ensure(markerVersion != dataVersion, "the delete marker reused the data version's id");

        await Label(s3, bucket, key, dataVersion);
        var read = S3Fidelity.TagSetAsDicts(await S3Fidelity.ReadObjectTagSet(s3, bucket, key, dataVersion));
        var label = new List<Dictionary<string, object?>> { new() { ["Key"] = "stage", ["Value"] = "archived" } };
        Ensure(Py.Equal(read, label), $"the hidden data version's tag set reads {Py.Repr(read)}, expected {Py.Repr(label)}");

        var error = await S3Fidelity.ExpectError(() => Label(s3, bucket, key, markerVersion), "the call was expected to be refused but succeeded");
        var got = (error.Code, error.Message, (int)error.StatusCode);
        Ensure(got == NotAllowed, $"tagging the delete marker gave {Py.Repr(got)}, expected {Py.Repr(NotAllowed)}");

        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        var markers = (listing.Versions ?? []).Where(v => v.IsDeleteMarker == true && v.Key == key).ToList();
        var shape = markers.Select(m => (m.VersionId == markerVersion, m.IsLatest == true)).ToList();
        Ensure(
            shape.SequenceEqual([(true, true)]),
            $"after the refused tagging the key's markers are {Py.Repr(markers.Select(m => (m.Key, m.VersionId, m.IsLatest)).ToList())}, expected the one current marker");

        var body = await GetVersionBytes(s3, bucket, key, dataVersion);
        Ensure(body.AsSpan().SequenceEqual("opening balance 100"u8), $"the data version's bytes are {Py.Repr(body)}");
    }

    /// <summary><c>s3.put_object_tagging(Bucket=bucket, Key=key, VersionId=version, Tagging=label)</c>.</summary>
    private static Task<PutObjectTaggingResponse> Label(IAmazonS3 s3, string bucket, string key, string version) =>
        s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = key,
            VersionId = version,
            Tagging = new Tagging { TagSet = [new Tag { Key = "stage", Value = "archived" }] },
        });

    private static async Task<byte[]> GetVersionBytes(IAmazonS3 s3, string bucket, string key, string version)
    {
        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = version });
        return await S3Fidelity.ReadBody(response);
    }
}
