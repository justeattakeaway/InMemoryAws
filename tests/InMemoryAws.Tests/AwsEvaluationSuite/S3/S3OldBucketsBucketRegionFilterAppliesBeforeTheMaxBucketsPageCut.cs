// Translated from behavioral/s3/check_s3_old_buckets_bucket_region_filter_applies_before_the_max_buckets_page_cut.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-bucket-region-filter-applies-before-the-max-buckets-page-cut</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsBucketRegionFilterAppliesBeforeTheMaxBucketsPageCut
{
    private const string Check = "s3-old-buckets-bucket-region-filter-applies-before-the-max-buckets-page-cut";

    /// <summary>
    /// ListBuckets with BucketRegion and MaxBuckets=1 pages only that region's buckets: a bucket of another region between them costs no page.
    ///
    /// Counting a region's buckets page by page is correct only if the region filter is applied before each page is cut.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-bucket-region-filter-applies-before-the-max-buckets-page-cut")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-rp-");
        var first = await NewBucket(ctx, $"{tok}-a", region, exact: true, tagValue: Check);
        var between = await NewBucket(ctx, $"{tok}-b", "us-east-1", exact: true, tagValue: Check);
        var last = await NewBucket(ctx, $"{tok}-c", region, exact: true, tagValue: Check);
        var s3 = ctx.S3Client(region);

        // Control: unfiltered, the foreign-region bucket sits between the two in name order.
        var names = await Poll(
            async () => ((await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok })).Buckets ?? []).Select(b => b.BucketName).ToList(),
            n => n.SequenceEqual([first, between, last]),
            timeoutS: 60.0,
            description: $"the three buckets list under {Py.Repr(tok)}");
        Ensure(names.SequenceEqual([first, between, last]), $"unfiltered listing under the prefix: {Py.Repr(names)}");

        var pages = new List<List<string>>();
        var tokens = new List<string?>();
        string? token = null;
        while (pages.Count < 5)
        {
            var resp = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = tok, BucketRegion = region, MaxBuckets = 1, ContinuationToken = token });
            pages.Add([.. (resp.Buckets ?? []).Select(b => b.BucketName)]);
            tokens.Add(resp.ContinuationToken);
            if (string.IsNullOrEmpty(resp.ContinuationToken))
            {
                break;
            }

            token = resp.ContinuationToken;
        }

        var want = new List<List<string>> { new() { first }, new() { last } };
        Ensure(
            Py.Equal(pages, want),
            $"BucketRegion={Py.Repr(region)} with MaxBuckets=1 must give exactly the pages {Py.Repr(want)}, "
            + $"never an empty page for the us-east-1 bucket between them; got {Py.Repr(pages)}");
        Ensure(
            !string.IsNullOrEmpty(tokens[0]) && tokens[^1] is null,
            $"the first page must carry a ContinuationToken and the last none; got {Py.Repr(tokens.Select(t => !string.IsNullOrEmpty(t)).ToList())}");
    }
}
