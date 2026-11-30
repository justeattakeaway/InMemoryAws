// Translated from behavioral/s3/check_s3_objver_paginated_version_listing_follows_key_and_version_markers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-paginated-version-listing-follows-key-and-version-markers</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverPaginatedVersionListingFollowsKeyAndVersionMarkers
{
    /// <summary>
    /// ListObjectVersions with MaxKeys=1 pages through versions and delete markers via
    /// NextKeyMarker/NextVersionIdMarker, one entry per page, reproducing the single-page listing
    /// exactly with no repeats.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-paginated-version-listing-follows-key-and-version-markers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-page-");
        await SeedEstate(ctx, bucket);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream("second revision"u8.ToArray()) });
        await s3.DeleteObjectAsync(bucket, ArchiveKey);

        var whole = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var want = Sorted((whole.Versions ?? []).Select(Entry));
        Ensure(
            want.Count == 4 && whole.IsTruncated == false,
            $"the estate is 2 archive entries (version + marker) and 2 prod versions; got {Py.Repr(want)}");

        var walked = new List<(string, string, bool?)>();
        var pages = 0;
        string? keyMarker = null;
        string? versionIdMarker = null;
        while (true)
        {
            var page = await s3.ListVersionsAsync(new ListVersionsRequest
            {
                BucketName = bucket,
                MaxKeys = 1,
                KeyMarker = keyMarker,
                VersionIdMarker = versionIdMarker,
            });
            pages++;
            var entries = (page.Versions ?? []).Select(Entry).ToList();
            Ensure(entries.Count == 1, $"MaxKeys=1 must return one entry per page; page {pages} had {Py.Repr(entries)}");
            walked.AddRange(entries);
            if (page.IsTruncated != true)
            {
                break;
            }

            Ensure(
                !string.IsNullOrEmpty(page.NextKeyMarker) && !string.IsNullOrEmpty(page.NextVersionIdMarker),
                $"a truncated version page must carry both NextKeyMarker and NextVersionIdMarker; page {pages} carried "
                + Py.Repr(new Dictionary<string, string?> { ["NextKeyMarker"] = page.NextKeyMarker, ["NextVersionIdMarker"] = page.NextVersionIdMarker }));
            keyMarker = page.NextKeyMarker;
            versionIdMarker = page.NextVersionIdMarker;
            Ensure(pages < 10, $"the walk did not terminate; walked {Py.Repr(walked)}");
        }

        Ensure(pages == 4, $"four entries at MaxKeys=1 is four pages; walked {pages}");
        Ensure(
            Sorted(walked).SequenceEqual(want) && walked.Distinct().Count() == 4,
            $"the paged walk must reproduce the one-page listing exactly, no repeats; walked {Py.Repr(walked)}, want {Py.Repr(want)}");
    }

    private static (string, string, bool?) Entry(S3ObjectVersion v) => (v.Key, v.VersionId, v.IsLatest);

    /// <summary>Python's <c>sorted</c> of (Key, VersionId, IsLatest) tuples: code-point order, False before True.</summary>
    private static List<(string, string, bool?)> Sorted(IEnumerable<(string, string, bool?)> entries) =>
        [.. entries.OrderBy(e => e.Item1, StringComparer.Ordinal).ThenBy(e => e.Item2, StringComparer.Ordinal).ThenBy(e => e.Item3)];
}
