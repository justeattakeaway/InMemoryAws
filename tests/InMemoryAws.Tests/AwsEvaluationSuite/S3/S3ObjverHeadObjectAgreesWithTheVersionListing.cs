// Translated from behavioral/s3/check_s3_objver_head_object_agrees_with_the_version_listing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-head-object-agrees-with-the-version-listing</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverHeadObjectAgreesWithTheVersionListing
{
    /// <summary>
    /// HeadObject on each key reports the same version id, size, ETag and LastModified as the listing.
    ///
    /// Listing and HEAD are separate code paths — one reads an index, the other the object record —
    /// so a store that updates one but not the other passes every single-path check.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-head-object-agrees-with-the-version-listing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-head-", tags: [("sim2real-behav", "true")]);
        await SeedEstate(ctx, bucket);

        var current = (await Latest(s3, bucket)).ToDictionary(v => v.Key, StringComparer.Ordinal);
        var names = current.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(names.SequenceEqual([ArchiveKey, ProdKey]), $"listing names {Py.Repr(names)}");
        foreach (var key in names)
        {
            var listed = current[key];
            var head = await S3Fidelity.HeadObject(s3, bucket, key);
            var seen = (head.VersionId, (long?)head.ContentLength, head.ETag, S3Fidelity.Utc(head.LastModified));
            var want = (listed.VersionId, listed.Size, listed.ETag, S3Fidelity.Utc(listed.LastModified));
            Ensure(
                seen == want,
                $"HeadObject on {Py.Repr(key)} must agree with the listing's current version on (VersionId, "
                + $"size, ETag, LastModified); HEAD reports {Py.Repr(seen)}, the listing {Py.Repr(want)}");
        }
    }
}
