// Translated from behavioral/s3/check_mbes_pre_versioning_object_is_purged_by_the_null_version_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-pre-versioning-object-is-purged-by-the-null-version-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesPreVersioningObjectIsPurgedByTheNullVersionId
{
    /// <summary>
    /// An object written before versioning lists as VersionId "null" and is purged by that id.
    ///
    /// It stays listed as noncurrent after a versioned overwrite, and deleting both ids empties the history.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-pre-versioning-object-is-purged-by-the-null-version-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "data", versioned: false);
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        var put = await Put(s3, bucket, key, File1);
        Ensure(put is null, $"an unversioned put must return no VersionId; got {Py.Repr(put)}");

        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        var newer = await Put(s3, bucket, key, File2);
        Ensure(newer != "null", "a put after enablement must mint a real version id");

        var entries = await Entries(s3, bucket);
        Ensure(
            entries.SequenceEqual([("version", key, newer, true), ("version", key, "null", false)]),
            $"the history must be the new version (latest) over the pre-versioning 'null' one; got {Repr(entries)}");
        using (var old = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = "null" }))
        {
            Ensure((await S3Fidelity.ReadBody(old)).SequenceEqual(File1), "the 'null' version must still read the pre-versioning bytes");
        }

        var output = await S3Fidelity.DeleteKeys(s3, bucket, entries.Select(e => new KeyVersion { Key = key, VersionId = e.VersionId }));
        var deletedIds = (output.DeletedObjects ?? []).Select(d => d.VersionId).Order(StringComparer.Ordinal).ToList();
        Ensure(
            deletedIds.SequenceEqual(new[] { newer, "null" }.Order(StringComparer.Ordinal)),
            $"both ids, the literal 'null' included, must be reported deleted; got Deleted={Py.Repr((output.DeletedObjects ?? []).Select(d => (d.Key, d.VersionId)).ToList())} Errors={S3Fidelity.DeleteErrorsRepr(output)}");
        Ensure((await Entries(s3, bucket)).Count == 0, "the purge must leave no history");
    }
}
