// Translated from behavioral/s3/check_create_bucket_unknown_location_constraint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-unknown-location-constraint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketUnknownLocationConstraintRejected
{
    /// <summary>Shaped like a Region code but outside the LocationConstraint enum.</summary>
    private const string Nowhere = "xx-nowhere-9";

    /// <summary>
    /// CreateBucket refuses a LocationConstraint naming no Region and creates nothing, while the
    /// same name with the endpoint's own Region is created and reports that Region as its location.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-unknown-location-constraint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-loccon-");
        // Registered first: a wrongly accepted create must not leak the bucket.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, region: Nowhere)),
            "the call was expected to be refused but returned a response");
        (string?, string?) expected = ("IllegalLocationConstraintException",
            $"The {Nowhere} location constraint is incompatible for the region specific endpoint this request was sent to.");
        Ensure(got == expected, $"LocationConstraint {Py.Repr(Nowhere)} was refused with {S3Fidelity.Repr(got)}");

        var absent = await S3Fidelity.HeadErrorPair(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "the call was expected to be refused but returned a response");
        Ensure(absent.Code == "404", $"the refused create left a bucket: HeadBucket gave {S3Fidelity.Repr(absent)}");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 takes no LocationConstraint

        var where = await S3Fidelity.BucketLocation(s3, bucket);
        var expectedRegion = ctx.Region == "us-east-1" ? null : ctx.Region;
        Ensure(where == expectedRegion, $"GetBucketLocation reports {Py.Repr(where)}, expected {Py.Repr(expectedRegion)}");
    }
}
