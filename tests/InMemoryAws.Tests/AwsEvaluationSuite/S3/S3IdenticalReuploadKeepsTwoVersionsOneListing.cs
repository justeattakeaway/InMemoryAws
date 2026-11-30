// Translated from behavioral/s3/check_s3_identical_reupload_keeps_two_versions_one_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-identical-reupload-keeps-two-versions-one-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3IdenticalReuploadKeepsTwoVersionsOneListing
{
    /// <summary>
    /// Re-uploading identical bytes to a versioned bucket mints a second version with the same
    /// ETag and size, and only the newer version IsLatest, while ListObjectsV2 still lists the key once.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-identical-reupload-keeps-two-versions-one-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "sim2real-scn-reup-");
        var key = Dir1 + Leaf;
        var first = (await Put(s3, bucket, key, Body)).VersionId;
        var second = (await Put(s3, bucket, key, Body)).VersionId;
        Ensure(first != second, $"two puts must mint two version ids; both are {Py.Repr(first)}");

        var listed = await ListAll(s3, bucket);
        var pairs = listed.Select(o => (o.Key, o.Size ?? 0)).ToList();
        Ensure(Py.Equal(pairs, new[] { (key, 14L) }), $"ListObjectsV2 shows current versions only, so one 14-byte key; got {Py.Repr(pairs)}");
        var versions = new List<S3ObjectVersion>();
        ListVersionsResponse page;
        var request = new ListVersionsRequest { BucketName = bucket, Prefix = key };
        do
        {
            page = await s3.ListVersionsAsync(request);
            versions.AddRange((page.Versions ?? []).Where(v => v.IsDeleteMarker != true));
            request.KeyMarker = page.NextKeyMarker;
            request.VersionIdMarker = page.NextVersionIdMarker;
        }
        while (page.IsTruncated == true);
        Ensure(versions.Count == 2, $"two versions must be retained; got {Py.Repr(versions.Select(v => v.VersionId).ToList())}");
        var ids = versions.Select(v => v.VersionId).ToHashSet();
        Ensure(ids.SetEquals([first, second]), $"the retained ids must be {Py.Repr(new[] { first, second }.Order(StringComparer.Ordinal).ToList())}; got {Py.Repr(ids.Order(StringComparer.Ordinal).ToList())}");
        var contents = versions.Select(v => (v.ETag, v.Size ?? 0)).ToHashSet();
        Ensure(contents.SetEquals([(S3Fidelity.Md5ETag(Body), 14L)]), $"both versions hold the same bytes; got {Py.Repr(versions.Select(v => (v.ETag, v.Size)).ToList())}");
        var latest = versions.Where(v => v.IsLatest == true).Select(v => v.VersionId).ToList();
        Ensure(Py.Equal(latest, new[] { second }), $"exactly the newer version {Py.Repr(second)} is latest; got {Py.Repr(latest)}");
    }
}
