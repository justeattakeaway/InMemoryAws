// Translated from behavioral/s3/check_s3_old_buckets_bucket_region_filter_on_a_foreign_endpoint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-bucket-region-filter-on-a-foreign-endpoint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsBucketRegionFilterOnAForeignEndpointRejected
{
    private const string ForeignEndpointMessage = "Requests with bucket-region specified must be made to the corresponding regional endpoint";

    /// <summary>
    /// BucketRegion naming a region other than the endpoint it was sent to is InvalidArgument (400)
    /// in both directions — us-east-1 named via a regional endpoint, and that region named via
    /// us-east-1 — while each filter sent to its own region's endpoint lists that region's bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-bucket-region-filter-on-a-foreign-endpoint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // region-pinned: us-east-1 is S3's original, non-regional endpoint; the mismatch it rejects is
        // defined only against a second, genuinely regional one.
        var region = Regional(ctx);
        var eastName = await NewBucket(ctx, "sim2real-scn-oldb-fe-e-", "us-east-1");
        var westName = await NewBucket(ctx, "sim2real-scn-oldb-fe-w-", region);
        var regional = ctx.S3Client(region);
        var east = ctx.S3Client("us-east-1");
        await Poll(async () => (await ListAll(east, eastName)).Count, n => n == 1, timeoutS: 60.0, description: $"{eastName} lists via us-east-1");
        await Poll(async () => (await ListAll(regional, westName)).Count, n => n == 1, timeoutS: 60.0, description: $"{westName} lists via {region}");

        var (code, status, message) = await S3Fidelity.BotoError(() => regional.ListBucketsAsync(new ListBucketsRequest { Prefix = eastName, BucketRegion = "us-east-1" }));
        Ensure(
            (code, message, status) == ("InvalidArgument", ForeignEndpointMessage, 400),
            $"BucketRegion='us-east-1' via the {region} endpoint must be rejected InvalidArgument/400 "
            + $"{Py.Repr(ForeignEndpointMessage)}; got {Py.Repr(code)}/{Py.Repr(message)}/{Py.Repr(status)}");
        var (code2, status2, message2) = await S3Fidelity.BotoError(() => east.ListBucketsAsync(new ListBucketsRequest { Prefix = westName, BucketRegion = region }));
        Ensure(
            (code2, message2, status2) == ("InvalidArgument", ForeignEndpointMessage, 400),
            $"BucketRegion={Py.Repr(region)} via the us-east-1 endpoint must be rejected InvalidArgument/400 "
            + $"{Py.Repr(ForeignEndpointMessage)}; got {Py.Repr(code2)}/{Py.Repr(message2)}/{Py.Repr(status2)}");

        var controlEast = ((await east.ListBucketsAsync(new ListBucketsRequest { Prefix = eastName, BucketRegion = "us-east-1" })).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(controlEast.SequenceEqual([eastName]), $"the positive control via us-east-1 must list {Py.Repr(eastName)}; got {Py.Repr(controlEast)}");
        var controlWest = ((await regional.ListBucketsAsync(new ListBucketsRequest { Prefix = westName, BucketRegion = region })).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(controlWest.SequenceEqual([westName]), $"the positive control via {region} must list {Py.Repr(westName)}; got {Py.Repr(controlWest)}");
    }
}
