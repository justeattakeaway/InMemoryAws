// Translated from behavioral/s3/check_delete_objects_naming_one_key_twice_writes_one_delete_marker.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-naming-one-key-twice-writes-one-delete-marker</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsNamingOneKeyTwiceWritesOneDeleteMarker
{
    private const string Check = "delete-objects-naming-one-key-twice-writes-one-delete-marker";
    private const string Key = "ledger/entry.txt";
    private const string VersionId = "[A-Za-z0-9._-]{1,1024}";

    /// <summary>
    /// A DeleteObjects request that names one key twice is applied once: one result entry and one
    /// delete marker for an unversioned entry, and one removal for a repeated version entry.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-naming-one-key-twice-writes-one-delete-marker")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-twice-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        await S3VersionedBatchDeletes.AwaitVersioning(s3, bucket);

        var first = (await S3BucketCompare.Put(s3, bucket, Key, "first body"u8.ToArray())).VersionId;
        var second = (await S3BucketCompare.Put(s3, bucket, Key, "second body"u8.ToArray())).VersionId;
        foreach (var vid in new[] { first, second })
        {
            Ensure(S3VersionedBatchDeletes.FullMatch(VersionId, vid), $"a put returned version id {Py.Repr(vid)}, which has no id shape");
        }

        Ensure(first != second, "two puts of one key returned the same version id");

        var answer = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = Key }, new KeyVersion { Key = Key });
        var deleted = answer.DeletedObjects ?? [];
        Ensure(S3VersionedBatchDeletes.NoErrors(answer), $"the doubled key drew errors: {S3Fidelity.DeleteErrorsRepr(answer)}");
        Ensure(deleted.Count == 1, $"two entries for one key gave {deleted.Count} result entries: {S3VersionedBatchDeletes.DeletedRepr(answer)}");
        var entry = deleted[0];
        Ensure(
            entry.Key == Key && entry.DeleteMarker == true,
            $"the result entry is not a delete marker for {Py.Repr(Key)}: {Py.Repr(S3VersionedBatchDeletes.AsDict(entry))}");
        var marker = entry.DeleteMarkerVersionId;
        Ensure(S3VersionedBatchDeletes.FullMatch(VersionId, marker), $"delete marker id {Py.Repr(marker)} has no id shape");

        var (versions, markers) = await S3VersionedBatchDeletes.History(s3, bucket, Key, v => v.Key == Key);
        Ensure(
            markers.SequenceEqual([(marker, true)]),
            $"expected the one reported marker as latest, the listing shows {markers.Count} markers: {Py.Repr(markers)}");
        Ensure(
            versions.Select(v => v.VersionId).Order(StringComparer.Ordinal).SequenceEqual(new[] { first, second }.Order(StringComparer.Ordinal))
                && !versions.Any(v => v.IsLatest == true),
            $"both versions should remain noncurrent, got {Py.Repr(versions)}");

        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), "a key behind a delete marker still served its body");
        Ensure(got == ("NoSuchKey", "The specified key does not exist."), $"reading the key behind the marker gave {S3Fidelity.Repr(got)}");
        using var newest = await S3Fidelity.GetObject(s3, bucket, Key, r => r.VersionId = second);
        var body = await S3Fidelity.ReadBody(newest);
        Ensure(body.AsSpan().SequenceEqual("second body"u8), $"the newer version now reads {Py.Repr(body)}");

        answer = await S3Fidelity.DeleteObjectsAnswer(
            s3, bucket, new KeyVersion { Key = Key, VersionId = first }, new KeyVersion { Key = Key, VersionId = first });
        deleted = answer.DeletedObjects ?? [];
        Ensure(S3VersionedBatchDeletes.NoErrors(answer), $"the doubled version drew errors: {S3Fidelity.DeleteErrorsRepr(answer)}");
        Ensure(
            deleted.Select(d => (d.Key, d.VersionId)).SequenceEqual([(Key, first)]),
            $"two entries for one version gave {deleted.Count} result entries: {S3VersionedBatchDeletes.DeletedRepr(answer)}");

        (versions, markers) = await S3VersionedBatchDeletes.History(s3, bucket, Key, v => v.Key == Key);
        Ensure(
            versions.Select(v => v.VersionId).SequenceEqual([second]),
            $"only the newer version should remain, the listing shows {versions.Count}: {Py.Repr(versions)}");
        Ensure(markers.SequenceEqual([(marker, true)]), $"the delete marker changed to {Py.Repr(markers)}");
    }
}
