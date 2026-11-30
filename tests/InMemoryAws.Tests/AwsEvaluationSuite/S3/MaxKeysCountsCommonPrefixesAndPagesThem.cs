// Translated from behavioral/s3/check_max_keys_counts_common_prefixes_and_pages_them.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Listing;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.max-keys-counts-common-prefixes-and-pages-them</summary>
[Category("AwsEvaluationSuite")]
public sealed class MaxKeysCountsCommonPrefixesAndPagesThem
{
    /// <summary>
    /// Five subdirectories, two objects in each, so a page boundary can fall INSIDE what the flat
    /// listing would see as one directory.
    /// </summary>
    private static readonly string[] Dirs = ["alpha/", "bravo/", "charlie/", "delta/", "echo/"];

    /// <summary>
    /// Over a bucket holding only subdirectories, each CommonPrefix consumes one unit of MaxKeys
    /// regardless of how many objects it hides, KeyCount agrees with the page on every hop, and the
    /// continuation token drains all subdirectories across an uneven final page, each exactly once.
    /// </summary>
    [Test]
    [DisplayName("s3.max-keys-counts-common-prefixes-and-pages-them")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");
        await S3Fidelity.TagBucket(s3, bucket, "true", "sim2real-behav");
        foreach (var d in Dirs)
        {
            foreach (var leaf in new[] { "a.txt", "b.txt" })
            {
                await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = d + leaf, ContentBody = "x" });
            }
        }

        var pages = new List<List<string>>();
        var truncation = new List<bool>();
        var request = new ListObjectsV2Request { BucketName = bucket, Delimiter = "/", MaxKeys = 2 };
        for (var i = 0; i < 10; i++) // bounded: 5 prefixes / 2 per page is 3 pages
        {
            var resp = await s3.ListObjectsV2Async(request);
            var page = Prefixes(resp);
            Ensure(Keys(resp).Count == 0, $"no object sits at the root, got {Py.Repr(Keys(resp))}");
            Ensure(resp.KeyCount == page.Count, $"KeyCount {Py.Repr(resp.KeyCount)} disagrees with the {page.Count} prefixes on the page");
            pages.Add(page);
            truncation.Add(resp.IsTruncated == true);
            if (resp.IsTruncated != true)
            {
                break;
            }

            request.ContinuationToken = resp.NextContinuationToken;
        }

        Ensure(
            pages.Select(p => p.Count).SequenceEqual([2, 2, 1]),
            $"5 prefixes at MaxKeys=2 should page as [2, 2, 1]; got pages {Py.Repr(pages)}");
        Ensure(truncation.SequenceEqual([true, true, false]), $"IsTruncated per page was {Py.Repr(truncation)}");
        var flat = pages.SelectMany(p => p).ToList();
        Ensure(flat.SequenceEqual(Dirs), $"following the token should yield each subdirectory exactly once, in order; got {Py.Repr(flat)}");
    }
}
