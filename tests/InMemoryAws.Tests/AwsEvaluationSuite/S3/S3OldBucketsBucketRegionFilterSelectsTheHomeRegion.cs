// Translated from behavioral/s3/check_s3_old_buckets_bucket_region_filter_selects_the_home_region.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-bucket-region-filter-selects-the-home-region</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsBucketRegionFilterSelectsTheHomeRegion
{
    /// <summary>
    /// ListBuckets is account-global (a regional endpoint lists a us-east-1 bucket too), and
    /// BucketRegion=&lt;region&gt; sent to that region's endpoint keeps only the buckets homed there.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-bucket-region-filter-selects-the-home-region")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-rg-");
        var here = await NewBucket(ctx, $"{tok}-r", region, exact: true);
        var eastHome = await NewBucket(ctx, $"{tok}-e", "us-east-1", exact: true);
        var s3 = ctx.S3Client(region);

        var allnames = await Poll(
            async () => (await ListAll(s3, tok)).Select(b => b.BucketName).Order(StringComparer.Ordinal).ToList(),
            n => n.Count == 2,
            timeoutS: 60.0,
            description: $"both buckets under {Py.Repr(tok)} via {region}");
        Ensure(
            allnames.SequenceEqual(new[] { here, eastHome }.Order(StringComparer.Ordinal)),
            $"the {region} endpoint must list buckets of every region; got {Py.Repr(allnames)}");
        var picked = await ListAll(s3, tok, bucketRegion: region);
        var pickedNames = picked.Select(b => b.BucketName).ToList();
        Ensure(pickedNames.SequenceEqual([here]), $"BucketRegion={Py.Repr(region)} must keep only {Py.Repr(here)}; got {Py.Repr(pickedNames)}");
        Ensure(
            picked.All(b => b.BucketRegion == region),
            $"every entry selected by the region filter must report that region; got {Py.Repr(picked.Select(b => (b.BucketName, b.BucketRegion)).ToList())}");
        var east = ctx.S3Client("us-east-1");
        var pickedEast = (await ListAll(east, tok, bucketRegion: "us-east-1")).Select(b => b.BucketName).ToList();
        Ensure(
            pickedEast.SequenceEqual([eastHome]),
            $"BucketRegion='us-east-1' via us-east-1 must keep only {Py.Repr(eastHome)}; got {Py.Repr(pickedEast)}");
    }
}
