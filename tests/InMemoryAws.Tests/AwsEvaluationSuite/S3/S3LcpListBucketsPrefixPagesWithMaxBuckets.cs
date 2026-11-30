// Translated from behavioral/s3/check_s3_lcp_list_buckets_prefix_pages_with_max_buckets.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-list-buckets-prefix-pages-with-max-buckets</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpListBucketsPrefixPagesWithMaxBuckets
{
    /// <summary>
    /// ListBuckets with Prefix returns exactly the check's three buckets, pages them 2 + 1 with
    /// MaxBuckets=2 and a ContinuationToken, reports each BucketRegion as the run's region, and returns
    /// nothing for a prefix that matches no bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-list-buckets-prefix-pages-with-max-buckets")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bas = FidelityContext.UniqueName("sim2real-lcp-lb-");
        List<string> names = [.. new[] { "a", "b", "c" }.Select(s => $"{bas}-{s}")];
        foreach (var name in names)
        {
            var request = new PutBucketRequest { BucketName = name, UseClientRegion = false };
            // us-east-1 only because CreateBucket refuses a LocationConstraint there; region is ctx.region.
            if (ctx.Region != "us-east-1")
            {
                request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) };
            }

            await s3.PutBucketAsync(request);
            ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        }

        var listed = await S3LcpFidelity.Settled(
            async () => (await S3CoreFidelity.ListBucketNames(s3, bas)).Order(StringComparer.Ordinal).ToList(),
            got => got.SequenceEqual(names),
            $"the three buckets under {bas}",
            streak: 2);
        Ensure(listed.SequenceEqual(names), $"ListBuckets(Prefix) returned {Py.Repr(listed)}");

        var page1 = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bas, MaxBuckets = 2 });
        Ensure(page1.Prefix == bas, $"page 1 echoes Prefix {Py.Repr(page1.Prefix)}");
        List<string> first = [.. (page1.Buckets ?? []).Select(b => b.BucketName)];
        Ensure(first.Count == 2, $"MaxBuckets=2 returned {Py.Repr(first)}");
        Ensure(!string.IsNullOrEmpty(page1.ContinuationToken), $"page 1 of 3 buckets carries no ContinuationToken: {Py.Repr(first)}");
        var page2 = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bas, MaxBuckets = 2, ContinuationToken = page1.ContinuationToken });
        List<string> second = [.. (page2.Buckets ?? []).Select(b => b.BucketName)];
        Ensure(page2.ContinuationToken is null, $"the last page still carries a token: {Py.Repr(page2.ContinuationToken)}");
        Ensure(first.Concat(second).SequenceEqual(names), $"the pages {Py.Repr(first)} + {Py.Repr(second)} do not partition {Py.Repr(names)} in name order");
        var regions = (page1.Buckets ?? []).Concat(page2.Buckets ?? []).ToDictionary(b => b.BucketName, b => b.BucketRegion);
        Ensure(regions.Values.Distinct().SequenceEqual([ctx.Region]), $"BucketRegion per bucket is {Py.Repr(regions)}, expected {Py.Repr(ctx.Region)}");

        var empty = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bas + "-zzz" });
        Ensure((empty.Buckets ?? []).Count == 0, $"a prefix matching nothing returned {Py.Repr((empty.Buckets ?? []).Select(b => b.BucketName).ToList())}");
    }
}
