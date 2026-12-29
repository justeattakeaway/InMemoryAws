// Translated from behavioral/s3/check_bucket_default_storage_class_lands_on_new_versions_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-storage-class-lands-on-new-versions-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultStorageClassLandsOnNewVersionsOnly
{
    private const string Check = "bucket-default-storage-class-lands-on-new-versions-only";

    /// <summary>
    /// <c>_minted_version(written, what)</c>: the version id a write in a versioned bucket returned, asserted
    /// to be a minted one: an opaque, URL-ready string of at most 1,024 bytes, never the <c>null</c> id.
    /// </summary>
    private static string MintedVersion(PutObjectResponse written, string what)
    {
        var value = written.VersionId;
        Ensure(S3VersionedBatchDeletes.FullMatch(@"\S+", value), $"{what} returned a version id that is not a token: {Py.Repr(value)}");
        Ensure(
            Encoding.UTF8.GetByteCount(value) <= 1024 && value != "null",
            $"{what} returned version id {Py.Repr(value)}, not a minted id of at most 1,024 bytes");
        return value;
    }

    private static async Task<Dictionary<string, string?>> ClassesByVersion(IAmazonS3 s3, string bucket, string key) =>
        (await S3ObjVerEstate.AllVersions(s3, bucket, key)).Versions
            .Where(v => v.Key == key)
            .ToDictionary(v => v.VersionId, v => v.StorageClass?.Value, StringComparer.Ordinal);

    /// <summary>
    /// A bucket default storage class set after a key was written applies to the key's next
    /// version only: the earlier version keeps STANDARD and becomes current again when the new one goes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucket-default-storage-class.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-storage-class-lands-on-new-versions-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-dscver-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string key = "catalog/item-7.json";
        var older = MintedVersion(await S3BucketCompare.Put(s3, bucket, key, """{"rev": 1}"""u8.ToArray()), "the first write");

        await S3Fidelity.SetDefaultStorageClass(s3, bucket, "INTELLIGENT_TIERING");
        var newer = MintedVersion(await S3BucketCompare.Put(s3, bucket, key, """{"rev": 2}"""u8.ToArray()), "the second write");
        Ensure(newer != older, "the second write did not mint a new version id");

        var classes = await ClassesByVersion(s3, bucket, key);
        var expected = new Dictionary<string, string?> { [older] = "STANDARD", [newer] = "INTELLIGENT_TIERING" };
        Ensure(
            Py.Equal(classes, expected),
            $"versions listed storage classes {Py.Repr(classes.Values.Order(StringComparer.Ordinal).ToList())}, expected the first " +
            "STANDARD and the second INTELLIGENT_TIERING");

        var current = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(current.VersionId == newer, "HeadObject did not report the newer version");
        Ensure(current.StorageClass?.Value == "INTELLIGENT_TIERING", $"the current version reports class {Py.Repr(current.StorageClass?.Value)}");
        // HeadObject leaves x-amz-storage-class out for a STANDARD object.
        var pinned = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, VersionId = older });
        Ensure((pinned.StorageClass?.Value ?? "STANDARD") == "STANDARD", $"the earlier version now reports class {Py.Repr(pinned.StorageClass?.Value)}");

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = newer });
        using var restored = await s3.GetObjectAsync(bucket, key);
        var body = await S3Fidelity.ReadBody(restored);
        Ensure(body.AsSpan().SequenceEqual("""{"rev": 1}"""u8), $"after removing the newer version GetObject served {Py.Repr(body)}");
        Ensure(restored.VersionId == older, "the earlier version did not become current");
        Ensure((restored.StorageClass?.Value ?? "STANDARD") == "STANDARD", $"the promoted version reports class {Py.Repr(restored.StorageClass?.Value)}");
    }
}
