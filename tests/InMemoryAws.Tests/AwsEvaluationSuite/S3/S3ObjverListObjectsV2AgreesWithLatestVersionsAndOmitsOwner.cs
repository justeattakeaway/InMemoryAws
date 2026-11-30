// Translated from behavioral/s3/check_s3_objver_list_objects_v2_agrees_with_latest_versions_and_omits_owner.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-list-objects-v2-agrees-with-latest-versions-and-omits-owner</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverListObjectsV2AgreesWithLatestVersionsAndOmitsOwner
{
    /// <summary>
    /// ListObjectsV2 and the IsLatest versions agree on every current fact; only the version listing carries Owner.
    ///
    /// On a bucket with no deletes, the two listings must give the same key, size, ETag and
    /// LastModified, while ListObjectsV2 carries no VersionId and omits Owner unless FetchOwner is set.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-list-objects-v2-agrees-with-latest-versions-and-omits-owner")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-lo2-");
        await SeedEstate(ctx, bucket);

        var v2 = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket });
        var contents = v2.S3Objects ?? [];
        var latest = await Latest(s3, bucket);
        var fromV2 = contents.Select(o => (o.Key, o.Size, o.ETag, S3Fidelity.Utc(o.LastModified))).OrderBy(o => o.Key, StringComparer.Ordinal).ToList();
        var fromVersions = latest.Select(o => (o.Key, o.Size, o.ETag, S3Fidelity.Utc(o.LastModified))).OrderBy(o => o.Key, StringComparer.Ordinal).ToList();
        Ensure(
            fromV2.SequenceEqual(fromVersions),
            $"ListObjectsV2 must describe exactly the IsLatest versions; v2 {Py.Repr(fromV2)} vs versions {Py.Repr(fromVersions)}");
        Ensure(v2.KeyCount == 2, $"KeyCount must count the two live keys; got {Py.Repr(v2.KeyCount)}");
        // The .NET SDK's S3Object has no VersionId, so the entries are read from the document S3 wrote.
        var entries = (await S3Fidelity.RawListObjectsV2(ctx, bucket, string.Empty)).Elements(S3Fidelity.S3Xml + "Contents").ToList();
        Ensure(
            entries.All(o => o.Element(S3Fidelity.S3Xml + "VersionId") is null),
            $"ListObjectsV2 entries carry no VersionId; got {Py.Repr(entries.Select(o => o.ToString()).ToList())}");
        Ensure(
            entries.All(o => o.Element(S3Fidelity.S3Xml + "Owner") is null) && contents.All(o => o.Owner is null),
            $"without FetchOwner, ListObjectsV2 must OMIT Owner; got {Py.Repr(contents.Select(o => o.Owner?.Id).ToList())}");
        Ensure(
            latest.All(v => !string.IsNullOrEmpty(v.Owner?.Id)),
            $"ListObjectVersions always carries Owner.ID; got {Py.Repr(latest.Select(v => v.Owner?.Id).ToList())}");
        var newestV2 = contents.MaxBy(o => S3Fidelity.Utc(o.LastModified))!.Key;
        Ensure(newestV2 == ArchiveKey, $"the v2 derivation picked {Py.Repr(newestV2)}");
    }
}
