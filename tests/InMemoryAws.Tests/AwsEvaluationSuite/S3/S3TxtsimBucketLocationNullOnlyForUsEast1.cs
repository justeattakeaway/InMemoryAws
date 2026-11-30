// Translated from behavioral/s3/check_s3_txtsim_bucket_location_null_only_for_us_east_1.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-bucket-location-null-only-for-us-east-1</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimBucketLocationNullOnlyForUsEast1
{
    /// <summary>
    /// GetBucketLocation reports a us-east-1 bucket's constraint as null and a us-west-2 bucket's
    /// as the string 'us-west-2', from either region's endpoint: the answer follows the bucket's own
    /// home region, never the caller's, which a region filter built on this value depends on.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-bucket-location-null-only-for-us-east-1")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var east = await MakeBucket(ctx, $"{estate}-east", region: "us-east-1", harden: false);
        var west = await MakeBucket(ctx, $"{estate}-west", region: "us-west-2", harden: false);

        // botocore reads an empty LocationConstraint as None, which the .NET SDK reads as a region, so
        // each GetBucketLocation is read off the wire.
        var seen = new Dictionary<(string, string), string?>();
        foreach (var caller in new[] { "us-east-1", "us-west-2" })
        {
            foreach (var name in new[] { east, west })
            {
                var (present, constraint) = await Location(ctx, caller, name);
                Ensure(
                    present,
                    $"GetBucketLocation must always carry the LocationConstraint member; from {caller} for {Py.Repr(name)} it returned none");
                seen[(caller, name)] = constraint;
            }
        }

        var want = new Dictionary<(string, string), string?>
        {
            [("us-east-1", east)] = null,
            [("us-east-1", west)] = "us-west-2",
            [("us-west-2", east)] = null,
            [("us-west-2", west)] = "us-west-2",
        };
        Ensure(
            seen.Count == want.Count && want.All(w => seen.TryGetValue(w.Key, out var v) && v == w.Value),
            $"a us-east-1 bucket's constraint must be null and a us-west-2 bucket's 'us-west-2', from either endpoint; observed {Py.Repr(seen.ToDictionary(e => $"{e.Key.Item1}/{e.Key.Item2}", e => e.Value))}");
    }
}
