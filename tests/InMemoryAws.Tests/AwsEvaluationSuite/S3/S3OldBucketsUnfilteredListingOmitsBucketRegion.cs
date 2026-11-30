// Translated from behavioral/s3/check_s3_old_buckets_unfiltered_listing_omits_bucket_region.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-unfiltered-listing-omits-bucket-region</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsUnfilteredListingOmitsBucketRegion
{
    /// <summary>
    /// A parameterless ListBuckets entry carries Name, CreationDate and BucketArn but OMITS BucketRegion;
    /// the same bucket listed with a Prefix carries BucketRegion naming its home region.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-unfiltered-listing-omits-bucket-region")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-shp-", region);
        foreach (var endpoint in new[] { "us-east-1", region })
        {
            var s3 = ctx.S3Client(endpoint);
            var bare = (await Poll(
                async () => ((await s3.ListBucketsAsync(new ListBucketsRequest())).Buckets ?? []).Where(b => b.BucketName == name).ToList(),
                e => e.Count == 1,
                timeoutS: 60.0,
                description: $"{name} in the parameterless listing via {endpoint}"))[0];
            var members = Members(bare);
            Ensure(
                members.SequenceEqual(["BucketArn", "CreationDate", "Name"]),
                $"via {endpoint}, a parameterless ListBuckets entry must carry exactly Name, CreationDate and BucketArn; got keys {Py.Repr(members)}");
            var filtered = ((await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = name })).Buckets ?? []).Where(b => b.BucketName == name).ToList();
            Ensure(filtered.Count == 1, $"via {endpoint}, Prefix={Py.Repr(name)} must list it once; got {Py.Repr(filtered.Select(Members).ToList())}");
            Ensure(
                filtered[0].BucketRegion == region,
                $"via {endpoint}, the Prefix-filtered entry must carry BucketRegion={Py.Repr(region)}; got {Py.Repr(filtered[0].BucketRegion)}");
        }
    }

    /// <summary><c>sorted(entry)</c>: the members the listing entry carried.</summary>
    private static List<string> Members(S3Bucket bucket)
    {
        var members = new List<string>();
        if (bucket.BucketArn is not null)
        {
            members.Add("BucketArn");
        }

        if (bucket.BucketRegion is not null)
        {
            members.Add("BucketRegion");
        }

        if (bucket.CreationDate is not null)
        {
            members.Add("CreationDate");
        }

        if (bucket.BucketName is not null)
        {
            members.Add("Name");
        }

        return members;
    }
}
