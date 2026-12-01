// Translated from behavioral/s3/check_mbes_plain_delete_hides_keys_but_keeps_version_history.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-plain-delete-hides-keys-but-keeps-version-history</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesPlainDeleteHidesKeysButKeepsVersionHistory
{
    /// <summary>
    /// Deleting without version ids empties the key listing but leaves every version plus a marker.
    ///
    /// GetObject answers NoSuchKey with x-amz-delete-marker, while ListObjectVersions still finds history.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-plain-delete-hides-keys-but-keeps-version-history")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "data");
        var service = Service(bucket);
        string[] keys = [$"{service}-file1.txt", $"{service}-file2.txt"];
        foreach (var (key, body) in keys.Zip([File1, File2]))
        {
            await Put(s3, bucket, key, body);
        }

        var resp = await S3Fidelity.DeleteKeys(s3, bucket, keys);
        var deleted = resp.DeletedObjects ?? [];
        Ensure(
            S3Fidelity.DeletedKeys(resp).SequenceEqual(keys.Order(StringComparer.Ordinal)),
            $"both keys must be reported deleted; got {Py.Repr(deleted.Select(d => d.Key).ToList())}");
        Ensure(
            deleted.All(d => d.DeleteMarker == true && !string.IsNullOrEmpty(d.DeleteMarkerVersionId)),
            $"a delete without a version id in a versioned bucket must CREATE a marker; got {Py.Repr(deleted.Select(d => (d.Key, d.DeleteMarker, d.DeleteMarkerVersionId)).ToList())}");

        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        Ensure(
            listed.KeyCount == 0 && (listed.S3Objects ?? []).Count == 0,
            $"the key listing must be empty once every key has a marker; got KeyCount={Py.Repr(listed.KeyCount)} Contents={Py.Repr((listed.S3Objects ?? []).Select(o => o.Key).ToList())}");

        var (code, _, message) = await Error(() => s3.GetObjectAsync(bucket, keys[0]));
        Ensure(code == "NoSuchKey", $"a key whose latest version is a marker reads as NoSuchKey; got {Py.Repr(code)}");
        Ensure(message == NoSuchKeyMessage, $"the NoSuchKey answer must carry the exact message {Py.Repr(NoSuchKeyMessage)}; got {Py.Repr(message)}");
        // botocore keeps the error's headers; read the same request off the wire.
        var raw = await S3Fidelity.RawObject(ctx, HttpMethod.Get, bucket, keys[0]);
        Ensure(
            raw.Header("x-amz-delete-marker") == "true",
            $"the 404 must flag the delete marker in x-amz-delete-marker; headers carry {Py.Repr(raw.Header("x-amz-delete-marker"))}");

        var entries = await Entries(s3, bucket);
        var versions = entries.Where(e => e.Kind == "version").ToList();
        var markers = entries.Where(e => e.Kind == "marker").ToList();
        Ensure(versions.Count == 2 && versions.All(e => !e.IsLatest), $"both seeded versions must survive as NONCURRENT; got {Repr(versions)}");
        Ensure(markers.Count == 2 && markers.All(e => e.IsLatest), $"each key must carry exactly one latest delete marker; got {Repr(markers)}");

        var probe = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, MaxKeys = 1 });
        var seen = (probe.Versions ?? []).Count;
        Ensure(
            seen == 1 && probe.IsTruncated == true,
            $"the verifier's MaxKeys=1 probe must still find one entry, with more behind it, after a plain delete; it saw {seen} entries, IsTruncated={Py.Repr(probe.IsTruncated)}");
    }
}
