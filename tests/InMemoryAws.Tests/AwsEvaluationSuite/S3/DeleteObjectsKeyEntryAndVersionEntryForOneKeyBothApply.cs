// Translated from behavioral/s3/check_delete_objects_key_entry_and_version_entry_for_one_key_both_apply.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-key-entry-and-version-entry-for-one-key-both-apply</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsKeyEntryAndVersionEntryForOneKeyBothApply
{
    private const string Check = "delete-objects-key-entry-and-version-entry-for-one-key-both-apply";
    private const string Key = "reports/summary.csv";
    private const string VersionId = "[A-Za-z0-9._-]{1,1024}";

    /// <summary>
    /// One DeleteObjects request holding a key-only entry and a version entry for the same key
    /// applies both: the named version is removed and a new delete marker becomes the latest.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/DeletingObjectVersions.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-key-entry-and-version-entry-for-one-key-both-apply")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mixdel-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);
        await S3VersionedBatchDeletes.AwaitVersioning(s3, bucket);

        var older = (await S3BucketCompare.Put(s3, bucket, Key, "a,b\n1,2\n"u8.ToArray())).VersionId;
        var newer = (await S3BucketCompare.Put(s3, bucket, Key, "a,b\n3,4\n"u8.ToArray())).VersionId;
        foreach (var vid in new[] { older, newer })
        {
            Ensure(S3VersionedBatchDeletes.FullMatch(VersionId, vid), $"a put returned version id {Py.Repr(vid)}, which has no id shape");
        }

        Ensure(older != newer, "two puts of one key returned the same version id");

        var answer = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = Key }, new KeyVersion { Key = Key, VersionId = newer });
        Ensure(S3VersionedBatchDeletes.NoErrors(answer), $"the mixed entries drew errors: {S3Fidelity.DeleteErrorsRepr(answer)}");
        var deleted = answer.DeletedObjects ?? [];
        var shown = S3VersionedBatchDeletes.DeletedRepr(answer);
        Ensure(deleted.Count == 2, $"two distinct entries gave {deleted.Count} result entries: {shown}");
        var byKind = new Dictionary<string, DeletedObject>(StringComparer.Ordinal);
        foreach (var d in deleted)
        {
            byKind[d.DeleteMarker == true && d.VersionId is null ? "marker" : "version"] = d;
        }

        Ensure(byKind.Count == 2, $"expected one marker and one version result: {shown}");
        Ensure(
            byKind["version"].VersionId == newer,
            $"the version entry reported {Py.Repr(byKind["version"].VersionId)}, not the version it named");
        var marker = byKind["marker"].DeleteMarkerVersionId;
        Ensure(S3VersionedBatchDeletes.FullMatch(VersionId, marker), $"the key-only entry reported marker id {Py.Repr(marker)}");
        Ensure(marker != older && marker != newer, "the new delete marker reused an object version's id");

        var (versions, markers) = await S3VersionedBatchDeletes.History(s3, bucket, Key);
        Ensure(
            versions.SequenceEqual([(older, false)]),
            $"only the older version should remain, noncurrent; the listing shows {Py.Repr(versions)}");
        Ensure(markers.SequenceEqual([(marker, true)]), $"expected the reported marker as latest, got {Py.Repr(markers)}");

        var gone = await S3Fidelity.Error(
            () => S3Fidelity.HeadObject(s3, bucket, Key, r => r.VersionId = newer), "the version the batch removed still answers HeadObject");
        var status = (int)gone.StatusCode;
        Ensure(status == 404, $"HeadObject of the removed version answered {status}");

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = Key, VersionId = marker });
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.AsSpan().SequenceEqual("a,b\n1,2\n"u8), $"with the marker gone the key reads {Py.Repr(body)}, not the older body");
    }
}
