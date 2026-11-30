// Translated from behavioral/s3/check_s3_old_buckets_us_east_1_location_is_null_while_listing_names_the_region.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-us-east-1-location-is-null-while-listing-names-the-region</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsUsEast1LocationIsNullWhileListingNamesTheRegion
{
    /// <summary>
    /// For a us-east-1 bucket GetBucketLocation returns a null LocationConstraint while the filtered
    /// listing and HeadBucket name "us-east-1"; a regional bucket reports its region in all three.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-us-east-1-location-is-null-while-listing-names-the-region")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-loc-");
        var eastHome = await NewBucket(ctx, $"{tok}-e", "us-east-1", exact: true);
        var here = await NewBucket(ctx, $"{tok}-r", region, exact: true);
        var s3 = ctx.S3Client(region);

        var listed = await Poll(
            async () => (await ListAll(s3, tok)).ToDictionary(b => b.BucketName, b => b.BucketRegion, StringComparer.Ordinal),
            d => d.Count == 2,
            timeoutS: 60.0,
            description: "both buckets list");
        Ensure(
            Py.Equal(listed, new Dictionary<string, string?> { [eastHome] = "us-east-1", [here] = region }),
            $"the filtered listing must name each bucket's home region; got {Py.Repr(listed)}");
        // botocore reads the empty LocationConstraint element as None; the .NET SDK as an empty string,
        // so the document is read.
        var locE = await S3CoreFidelity.RawBucketSubresource(ctx, eastHome, "location");
        var constraint = System.Xml.Linq.XElement.Parse(locE);
        Ensure(
            constraint.Name.LocalName == "LocationConstraint" && constraint.Value.Length == 0,
            $"GetBucketLocation for a us-east-1 bucket must return a null LocationConstraint; got {Py.Repr(locE)}");
        var locR = (await s3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = here })).Location?.Value;
        Ensure(locR == region, $"GetBucketLocation for a {region} bucket must say {Py.Repr(region)}; got {Py.Repr(locR)}");
        var headE = (await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = eastHome })).BucketRegion;
        Ensure(headE == "us-east-1", $"HeadBucket must name 'us-east-1' (not null); got {Py.Repr(headE)}");
        var headR = (await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = here })).BucketRegion;
        Ensure(headR == region, $"HeadBucket must name {Py.Repr(region)}; got {Py.Repr(headR)}");
    }
}
