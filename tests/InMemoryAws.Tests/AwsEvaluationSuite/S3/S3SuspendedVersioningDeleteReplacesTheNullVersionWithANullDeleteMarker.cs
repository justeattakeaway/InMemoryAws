// Translated from behavioral/s3/check_s3_suspended_versioning_delete_replaces_the_null_version_with_a_null_delete_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-suspended-versioning-delete-replaces-the-null-version-with-a-null-delete-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3SuspendedVersioningDeleteReplacesTheNullVersionWithANullDeleteMarker
{
    private const string Check = "s3-suspended-versioning-delete-replaces-the-null-version-with-a-null-delete-marker";
    private const string Key = "samplefile.txt";
    private const string Unexpected = "the call succeeded where real AWS rejects it";

    /// <summary>
    /// With versioning Suspended, a DeleteObject replaces the null version with a delete marker whose
    /// version id is "null", so its bytes are gone for good while a version from the Enabled era survives.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/DeletingObjectsfromVersioningSuspendedBuckets.html
    /// </summary>
    [Test]
    [DisplayName("s3.s3-suspended-versioning-delete-replaces-the-null-version-with-a-null-delete-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var enabledBody = "Hello, this is a sample text file!"u8.ToArray();
        var nullBody = "Hello, this is the rewritten sample text file!"u8.ToArray();
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", Check, "sim2real-susdel-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        var kept = (await Put(s3, bucket, enabledBody)).VersionId;
        Ensure(kept is not null and not "null", $"an Enabled-era write must get a real version id; got {Py.Repr(kept)}");

        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Suspended);
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status == "Suspended", $"versioning reads Suspended not met within 60.0s; last result: {Py.Repr(status)}");
        var put = await Put(s3, bucket, nullBody);
        Ensure(put.VersionId is null, $"a Suspended-era write is the null version and returns no VersionId; got {Py.Repr(put.VersionId)}");
        var nullBytes = await Read(s3, bucket, "null");
        Ensure(nullBytes.AsSpan().SequenceEqual(nullBody), $"the null version must hold the rewrite; got {Py.Repr(nullBytes)}");

        var deleted = await s3.DeleteObjectAsync(bucket, Key);
        Ensure(
            (deleted.DeleteMarker, deleted.VersionId) == ("true", "null"),
            $"a delete under Suspended must write a delete marker with version id 'null'; got {Py.Repr((deleted.DeleteMarker == "true" ? (object)true : deleted.DeleteMarker, deleted.VersionId))}");

        var listing = (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Key })).Versions ?? [];
        var versions = listing.Where(v => v.IsDeleteMarker != true).Select(v => (v.VersionId, v.IsLatest == true)).ToList();
        var markers = listing.Where(v => v.IsDeleteMarker == true).Select(v => (v.VersionId, v.IsLatest == true)).ToList();
        Ensure(
            Py.Equal(versions, new[] { (kept, false) }) && Py.Equal(markers, new[] { ("null", true) }),
            $"the null version must be replaced by the null marker and only the Enabled-era version remain; versions={Py.Repr(versions)}, markers={Py.Repr(markers)}");

        var current = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), Unexpected);
        Ensure(current == ("NoSuchKey", "The specified key does not exist."), $"the key behind the null delete marker must read NoSuchKey; got {S3Fidelity.Repr(current)}");
        var byNull = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = "null" }), Unexpected);
        Ensure(
            byNull == ("MethodNotAllowed", "The specified method is not allowed against this resource."),
            $"version id 'null' now names the delete marker, so a GET of it must be MethodNotAllowed; got {S3Fidelity.Repr(byNull)}");
        var survivor = await Read(s3, bucket, kept);
        Ensure(survivor.AsSpan().SequenceEqual(enabledBody), $"the Enabled-era version must keep its bytes; got {Py.Repr(survivor)}");
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, byte[] body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(body) });

    private static async Task<byte[]> Read(IAmazonS3 s3, string bucket, string versionId)
    {
        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = versionId });
        return await S3Fidelity.ReadBody(response);
    }
}
