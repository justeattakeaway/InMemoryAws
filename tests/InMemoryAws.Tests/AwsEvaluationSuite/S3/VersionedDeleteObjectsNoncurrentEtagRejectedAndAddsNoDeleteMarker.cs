// Translated from behavioral/s3/check_versioned_delete_objects_noncurrent_etag_rejected_and_adds_no_delete_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioned-delete-objects-noncurrent-etag-rejected-and-adds-no-delete-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionedDeleteObjectsNoncurrentEtagRejectedAndAddsNoDeleteMarker
{
    private const string Check = "versioned-delete-objects-noncurrent-etag-rejected-and-adds-no-delete-marker";
    private const string PreconditionMessage = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// On a versioned bucket a DeleteObjects ETag is checked against the current version only:
    /// a noncurrent version's ETag fails that entry with PreconditionFailed and adds no delete marker.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-deletes.html
    /// </summary>
    [Test]
    [DisplayName("s3.versioned-delete-objects-noncurrent-etag-rejected-and-adds-no-delete-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, s3);

        const string held = "held/report.txt";
        const string plain = "plain/notes.txt";
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = held, ContentBody = "first revision of the report" });
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = held, ContentBody = "second, longer revision of the report" });
        var other = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = plain, ContentBody = "notes kept beside the report" });
        Ensure(first.ETag != second.ETag, $"two different bodies under one key share the ETag {Py.Repr(first.ETag)}");

        // The held key's entry names its noncurrent version's ETag; the plain key's names its own.
        var resp = await DeleteObjects(s3, bucket, [new KeyVersion { Key = held, ETag = first.ETag }, new KeyVersion { Key = plain, ETag = other.ETag }]);
        var errors = (resp.DeleteErrors ?? []).Select(e => (e.Key, e.Code, e.Message)).ToList();
        (string, string, string)[] want = [(held, "PreconditionFailed", PreconditionMessage)];
        Ensure(errors.SequenceEqual(want), $"Errors were {ErrorsRepr(errors)}, expected {ErrorsRepr([.. want])}");
        var deleted = (resp.DeletedObjects ?? []).Select(d => (d.Key, d.DeleteMarker)).ToList();
        Ensure(deleted.SequenceEqual([(plain, (bool?)true)]), $"Deleted was {DeletedRepr(deleted)}, expected only {Py.Repr(plain)} with a delete marker");
        var plainMarker = resp.DeletedObjects![0].DeleteMarkerVersionId;
        Ensure(!string.IsNullOrEmpty(plainMarker), $"the plain key's delete names no marker version: {Py.Repr(resp.DeletedObjects[0].Key)}");

        var (heldVersions, heldMarkers) = await VersionsOf(s3, bucket, held);
        Ensure(heldMarkers.Count == 0, $"the refused entry left delete markers {VersionsRepr(heldMarkers)}");
        var wantHeld = Sorted([(first.VersionId, false), (second.VersionId, true)]);
        Ensure(Sorted(heldVersions).SequenceEqual(wantHeld), $"held key versions are {VersionsRepr(Sorted(heldVersions))}, expected {VersionsRepr(wantHeld)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, held);
        Ensure(body.SequenceEqual("second, longer revision of the report"u8.ToArray()), $"the held key's current body is {Py.Repr(body)}, not its second revision");

        var (plainVersions, plainMarkers) = await VersionsOf(s3, bucket, plain);
        Ensure(plainMarkers.SequenceEqual([(plainMarker, true)]), $"plain key markers are {VersionsRepr(plainMarkers)}, expected one latest marker");
        Ensure(plainVersions.SequenceEqual([(other.VersionId, false)]), $"plain key versions are {VersionsRepr(plainVersions)}, expected its one version kept noncurrent");
        var head = await S3Fidelity.Error(() => s3.GetObjectMetadataAsync(bucket, plain), "expected the read to be refused, but it returned");
        var status = ((int)head.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Ensure(status == "404", $"a versionless read of the deleted plain key answered {Py.Repr(status)}");
        using (var kept = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = plain, VersionId = other.VersionId }))
        {
            var keptBody = await S3Fidelity.ReadBody(kept);
            Ensure(keptBody.SequenceEqual("notes kept beside the report"u8.ToArray()), $"the plain key's kept version reads {Py.Repr(keptBody)}");
        }

        // The same entry with the current version's ETag is accepted.
        var retry = await DeleteObjects(s3, bucket, [new KeyVersion { Key = held, ETag = second.ETag }]);
        var retryErrors = (retry.DeleteErrors ?? []).Select(e => (e.Key, e.Code, e.Message)).ToList();
        Ensure(retryErrors.Count == 0, $"the current ETag was refused: {ErrorsRepr(retryErrors)}");
        var redone = (retry.DeletedObjects ?? []).Select(d => (d.Key, d.DeleteMarker)).ToList();
        Ensure(redone.SequenceEqual([(held, (bool?)true)]), $"Deleted was {DeletedRepr(redone)}, expected {Py.Repr(held)} with a marker");
        (heldVersions, heldMarkers) = await VersionsOf(s3, bucket, held);
        Ensure(heldMarkers.Select(m => m.IsLatest).SequenceEqual([true]), $"after the accepted delete the held key's markers are {VersionsRepr(heldMarkers)}");
        var wantKept = Sorted([(first.VersionId, false), (second.VersionId, false)]);
        Ensure(Sorted(heldVersions).SequenceEqual(wantKept), $"held key versions are {VersionsRepr(Sorted(heldVersions))}, expected both kept noncurrent");
    }

    /// <summary><c>_new_versioned_bucket</c>: a tagged bucket with versioning on; its teardown removes every version.</summary>
    private static async Task<string> NewVersionedBucket(FidelityContext ctx, IAmazonS3 s3)
    {
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-vdelcond-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        var status = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(status == "Enabled", $"bucket versioning reads {Py.Repr(status)} after enabling it");
        return bucket;
    }

    /// <summary>DeleteObjects as botocore returns it: the .NET SDK raises DeleteObjectsException for a response with Errors.</summary>
    private static async Task<DeleteObjectsResponse> DeleteObjects(IAmazonS3 s3, string bucket, List<KeyVersion> objects)
    {
        try
        {
            return await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = objects });
        }
        catch (DeleteObjectsException ex)
        {
            return ex.Response;
        }
    }

    /// <summary><c>_versions_of(s3, bucket, key)</c>: (object versions, delete markers) of exactly the key, each as (VersionId, IsLatest).</summary>
    private static async Task<(List<(string VersionId, bool IsLatest)> Versions, List<(string VersionId, bool IsLatest)> Markers)> VersionsOf(IAmazonS3 s3, string bucket, string key)
    {
        var (versions, markers) = await S3ObjVerEstate.AllVersions(s3, bucket, key);
        return (
            [.. versions.Where(v => v.Key == key).Select(v => (v.VersionId, v.IsLatest == true))],
            [.. markers.Where(m => m.Key == key).Select(m => (m.VersionId, m.IsLatest == true))]);
    }

    private static List<(string VersionId, bool IsLatest)> Sorted(List<(string VersionId, bool IsLatest)> versions) =>
        [.. versions.OrderBy(v => v.VersionId, StringComparer.Ordinal).ThenBy(v => v.IsLatest)];

    private static string VersionsRepr(List<(string VersionId, bool IsLatest)> versions) =>
        "[" + string.Join(", ", versions.Select(v => $"({Py.Repr(v.VersionId)}, {(v.IsLatest ? "True" : "False")})")) + "]";

    private static string ErrorsRepr(List<(string Key, string Code, string Message)> errors) =>
        "[" + string.Join(", ", errors.Select(e => $"({Py.Repr(e.Key)}, {Py.Repr(e.Code)}, {Py.Repr(e.Message)})")) + "]";

    private static string DeletedRepr(List<(string Key, bool? DeleteMarker)> deleted) =>
        "[" + string.Join(", ", deleted.Select(d => $"({Py.Repr(d.Key)}, {Py.Repr(d.DeleteMarker)})")) + "]";
}
