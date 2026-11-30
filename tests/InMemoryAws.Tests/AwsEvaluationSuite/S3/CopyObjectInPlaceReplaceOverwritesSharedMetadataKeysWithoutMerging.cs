// Translated from behavioral/s3/check_copy_object_in_place_replace_overwrites_shared_metadata_keys_without_merging.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-in-place-replace-overwrites-shared-metadata-keys-without-merging</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectInPlaceReplaceOverwritesSharedMetadataKeysWithoutMerging
{
    private const string Check = "copy-object-in-place-replace-overwrites-shared-metadata-keys-without-merging";
    private const string Key = "catalog/item.json";
    private static readonly byte[] Body = "{\"sku\": \"A-100\", \"qty\": 4}"u8.ToArray();
    private static readonly Dictionary<string, string> Original = new() { ["colour"] = "red", ["size"] = "small" };
    private static readonly Dictionary<string, string> Edited = new() { ["colour"] = "blue", ["finish"] = "matte" };

    /// <summary>
    /// Copying an object onto itself with REPLACE overwrites a shared metadata key's value and drops
    /// unrestated keys instead of merging; the prior version keeps its metadata and can be restored.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-in-place-replace-overwrites-shared-metadata-keys-without-merging")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdedit");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketVersioningAsync(new PutBucketVersioningRequest
        {
            BucketName = bucket,
            VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
        });

        var put = new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body), ContentType = "application/json" };
        foreach (var (name, value) in Original)
        {
            put.Metadata[name] = value;
        }

        var original = (await s3.PutObjectAsync(put)).VersionId;

        var copy = new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = Key,
            DestinationBucket = bucket,
            DestinationKey = Key,
            MetadataDirective = S3MetadataDirective.REPLACE,
            ContentType = "application/json",
        };
        foreach (var (name, value) in Edited)
        {
            copy.Metadata[name] = value;
        }

        var edited = await s3.CopyObjectAsync(copy);
        var editedVersion = edited.VersionId;
        Ensure(editedVersion != original, "the in-place copy did not create a new version");

        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        var headMetadata = S3Fidelity.UserMetadata(head.Metadata);
        Ensure(
            Py.Equal(headMetadata, Edited),
            $"after an in-place REPLACE the current metadata is {Py.Repr(headMetadata)}; expected exactly {Py.Repr(Edited)}, with colour overwritten and size dropped rather than merged");
        Ensure(head.VersionId == editedVersion, "a versionless HeadObject does not read the version the copy created");

        var prior = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, VersionId = original });
        var priorMetadata = S3Fidelity.UserMetadata(prior.Metadata);
        Ensure(Py.Equal(priorMetadata, Original), $"the version the copy read from now carries {Py.Repr(priorMetadata)}, not {Py.Repr(Original)}");

        var restored = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket, SourceKey = Key, SourceVersionId = original, DestinationBucket = bucket, DestinationKey = Key,
        });
        Ensure(restored.SourceVersionId == original, "the restoring copy did not report the older version as its source");
        using (var current = await s3.GetObjectAsync(bucket, Key))
        {
            var currentMetadata = S3Fidelity.UserMetadata(current.Metadata);
            var currentBody = await S3Fidelity.ReadBody(current);
            Ensure(
                Py.Equal(currentMetadata, Original) && currentBody.SequenceEqual(Body),
                $"copying the older version back gave metadata {Py.Repr(currentMetadata)}; expected {Py.Repr(Original)} and the original body");
        }

        var versions = new List<string>();
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = Key });
        versions.AddRange((listing.Versions ?? []).Where(v => v.Key == Key && !v.IsDeleteMarker.GetValueOrDefault()).Select(v => v.VersionId));
        var expected = new[] { original, editedVersion, restored.VersionId }.Order(StringComparer.Ordinal).ToList();
        Ensure(
            versions.Order(StringComparer.Ordinal).SequenceEqual(expected),
            $"the key holds {versions.Count} versions; expected the original, the edit and the restore");
    }
}
