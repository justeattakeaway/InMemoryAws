// Translated from behavioral/s3/check_versioned_bucket_delete_with_noncurrent_versions_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versioned-bucket-delete-with-noncurrent-versions-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionedBucketDeleteWithNoncurrentVersionsRejected
{
    /// <summary>
    /// Two independent keyspaces sharing one bucket, so the version history can be purged one at a
    /// time instead of all at once.
    /// </summary>
    private static readonly string[] Tenants = ["onyx-test", "demo-tenant"];

    private const string IndexHtml = """
        <!DOCTYPE html>
        <html><head><title>Tenant Application</title></head>
        <body><h1>Welcome</h1><script src="app.js"></script></body>
        </html>
        """;

    /// <summary>The exact messages real AWS returns for these two refusals.</summary>
    private const string BucketNotEmptyMsg = "The bucket you tried to delete is not empty. You must delete all versions in the bucket.";

    private const string NoSuchBucketMsg = "The specified bucket does not exist";

    private const string Unexpected = "the call succeeded; real AWS rejects it, so there is no error to read";

    /// <summary>
    /// DeleteBucket keeps refusing BucketNotEmpty until every tenant's noncurrent version and
    /// delete marker are gone: purging one tenant's history while the other's remains is not enough.
    /// </summary>
    [Test]
    [DisplayName("s3.versioned-bucket-delete-with-noncurrent-versions-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.HardenedBucket(ctx, "sim2real-cfmt-del-", b => S3Fidelity.EnforceSslPolicy(b, "DenyNonSSL"));
        var keys = Tenants.ToDictionary(t => t, t => $"{t}/index.html");
        foreach (var key in keys.Values)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = IndexHtml, ContentType = "text/html" });
            await s3.DeleteObjectAsync(bucket, key);
        }

        var current = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(current == 0, $"after deleting every key the current listing holds {Py.Repr(current)}");

        var got = await S3Fidelity.ErrorPair(() => s3.DeleteBucketAsync(bucket), Unexpected);
        Ensure(
            got == ("BucketNotEmpty", BucketNotEmptyMsg),
            $"deleting a bucket with noncurrent versions was refused with {S3Fidelity.Repr(got)}, expected ('BucketNotEmpty', {Py.Repr(BucketNotEmptyMsg)})");
        var byKey = await VersionsByKey(s3, bucket);
        Ensure(
            byKey.Keys.ToHashSet().SetEquals(keys.Values),
            $"expected both tenant keys {Py.Repr(keys.Values.Order(StringComparer.Ordinal).ToList())} in the version history, got {Py.Repr(byKey.Keys.Order(StringComparer.Ordinal).ToList())}");
        foreach (var (key, versionIds) in byKey)
        {
            Ensure(versionIds.Count == 2, $"{Py.Repr(key)} must hold one version and one delete marker, got {versionIds.Count}");
        }

        // Purge only the first tenant's history. The second tenant's version and marker still remain,
        // so DeleteBucket must keep refusing: BucketNotEmpty is "any version left", not a threshold.
        var firstKey = keys[Tenants[0]];
        await Purge(s3, bucket, firstKey, byKey[firstKey]);
        got = await S3Fidelity.ErrorPair(() => s3.DeleteBucketAsync(bucket), Unexpected);
        Ensure(
            got == ("BucketNotEmpty", BucketNotEmptyMsg),
            $"the first tenant's history is purged but the second tenant's remains; expected the same refusal ('BucketNotEmpty', {Py.Repr(BucketNotEmptyMsg)}), got {S3Fidelity.Repr(got)}");

        var secondKey = keys[Tenants[1]];
        await Purge(s3, bucket, secondKey, byKey[secondKey]);
        await s3.DeleteBucketAsync(bucket);
        var gone = await FidelityContext.CaptureError(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }));
        var goneCode = gone is null ? ("<succeeded>", string.Empty) : (gone.Code, gone.Message);
        Ensure(goneCode == ("NoSuchBucket", NoSuchBucketMsg), $"the deleted bucket still answers: {S3Fidelity.Repr(goneCode)}");
    }

    /// <summary><c>_versions_by_key(s3, bucket)</c>: every version id and delete-marker id, grouped by key.</summary>
    private static async Task<Dictionary<string, List<string>>> VersionsByKey(IAmazonS3 s3, string bucket)
    {
        var page = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var entries = page.Versions ?? [];
        var byKey = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var v in entries.Where(v => v.IsDeleteMarker != true).Concat(entries.Where(v => v.IsDeleteMarker == true)))
        {
            if (!byKey.TryGetValue(v.Key, out var ids))
            {
                byKey[v.Key] = ids = [];
            }

            ids.Add(v.VersionId);
        }

        return byKey;
    }

    private static Task<DeleteObjectsResponse> Purge(IAmazonS3 s3, string bucket, string key, List<string> versionIds) =>
        s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. versionIds.Select(vid => new KeyVersion { Key = key, VersionId = vid })],
        });
}
