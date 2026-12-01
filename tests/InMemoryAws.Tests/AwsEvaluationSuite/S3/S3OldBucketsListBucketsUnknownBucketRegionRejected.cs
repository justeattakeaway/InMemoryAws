// Translated from behavioral/s3/check_s3_old_buckets_list_buckets_unknown_bucket_region_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-list-buckets-unknown-bucket-region-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsListBucketsUnknownBucketRegionRejected
{
    private const string UnknownRegionMsg = "Argument value not-a-region is not a valid AWS Region";

    /// <summary>
    /// ListBuckets(BucketRegion="not-a-region") is InvalidArgument (400) with S3's own message;
    /// BucketRegion naming the endpoint's own region lists the check's bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-list-buckets-unknown-bucket-region-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-br-", region);
        var s3 = ctx.S3Client(region);
        await Poll(async () => (await ListAll(s3, name)).Count, n => n == 1, timeoutS: 60.0, description: $"{name} lists");

        var (code, status, message) = await S3Fidelity.BotoError(() => s3.ListBucketsAsync(new ListBucketsRequest { Prefix = name, BucketRegion = "not-a-region" }));
        Ensure(
            (code, status) == ("InvalidArgument", 400),
            $"BucketRegion='not-a-region' must be rejected InvalidArgument/400; got {Py.Repr(code)}/{Py.Repr(status)}");
        Ensure(
            message == UnknownRegionMsg,
            $"InvalidArgument for BucketRegion='not-a-region' must carry S3's own message; got {Py.Repr(message)}");
        var control = ((await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = name, BucketRegion = region })).Buckets ?? []).Select(b => b.BucketName).ToList();
        Ensure(control.SequenceEqual([name]), $"the positive control BucketRegion={Py.Repr(region)} must list {Py.Repr(name)}; got {Py.Repr(control)}");
    }
}
