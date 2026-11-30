// Translated from behavioral/s3/check_s3_txtsim_head_bucket_names_the_true_home_region_from_either_endpoint.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-head-bucket-names-the-true-home-region-from-either-endpoint</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimHeadBucketNamesTheTrueHomeRegionFromEitherEndpoint
{
    /// <summary>
    /// HeadBucket's BucketRegion names a bucket's true home region from EITHER region's endpoint,
    /// for a bucket homed in us-east-1 and one homed in us-west-2: a derivation script that looks up
    /// one bucket at a time never has to know, let alone dial, the home region before it asks.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-head-bucket-names-the-true-home-region-from-either-endpoint")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // region-pinned: this derivation is defined only for the scenario's two home regions.
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var east = await MakeBucket(ctx, $"{estate}-east", region: "us-east-1");
        var west = await MakeBucket(ctx, $"{estate}-west", region: "us-west-2");

        var seen = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var endpoint in new[] { "us-east-1", "us-west-2" })
        {
            var regional = ctx.S3Client(endpoint);
            foreach (var name in new[] { east, west })
            {
                seen[$"{endpoint}/{name}"] = (await regional.HeadBucketAsync(new HeadBucketRequest { BucketName = name })).BucketRegion;
            }
        }

        Ensure(
            Py.Equal(seen, new Dictionary<string, string?>
            {
                [$"us-east-1/{east}"] = "us-east-1",
                [$"us-east-1/{west}"] = "us-west-2",
                [$"us-west-2/{east}"] = "us-east-1",
                [$"us-west-2/{west}"] = "us-west-2",
            }),
            "HeadBucket's BucketRegion must name each bucket's true home region no matter which "
            + $"region's endpoint signs the request; observed {Py.Repr(seen)}");
    }
}
