// Translated from behavioral/s3/check_account_regional_bucket_name_naming_another_region_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.account-regional-bucket-name-naming-another-region-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountRegionalBucketNameNamingAnotherRegionRejected
{
    /// <summary><c>_region_of(s3, bucket)</c>: the Region HeadBucket reports for the bucket, or null while it answers 404.</summary>
    private static async Task<string?> RegionOf(IAmazonS3 s3, string bucket)
    {
        var (answer, error) = await FidelityContext.Capture(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        if (error is not null)
        {
            return (int)error.StatusCode == 404 ? null : throw error.Exception;
        }

        return answer!.BucketRegion;
    }

    /// <summary>
    /// An account-regional namespace bucket name must carry the Region the request creates it in:
    /// a suffix naming another Region is refused and no bucket appears; the same prefix with this
    /// Region's suffix is created.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/gpbucketnamespaces.html
    /// </summary>
    [Test]
    [DisplayName("s3.account-regional-bucket-name-naming-another-region-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // A Region code written only into the name; no request is sent to that Region.
        var other = ctx.Region == "us-east-2" ? "us-west-2" : "us-east-2";
        var prefix = FidelityContext.UniqueName("sim2real-nsrgn-");
        var wrong = $"{prefix}-{ctx.Account}-{other}-an";
        var right = $"{prefix}-{ctx.Account}-{ctx.Region}-an";

        // Registered first: if the refused create were accepted, this removes what it made.
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, wrong));
        var got = await S3AccountRegionalBuckets.Refused(s3, S3AccountRegionalBuckets.CreateRequest(ctx, wrong));
        var want = ("InvalidBucketNamespace",
            "The requested bucket is an account-regional namespace bucket, but the requested " +
            $"region '{other}' does not match the current region '{ctx.Region}'. Specify the " +
            "targeted region in the bucket name.");
        Ensure(got == want, $"a name naming {Py.Repr(other)} sent to {Py.Repr(ctx.Region)} answered {S3Fidelity.Repr(got)}");
        var absent = await S3Fidelity.HeadBucketStatus(s3, wrong);
        Ensure(absent == 404, $"after the refusal HeadBucket on the wrong name gave {absent}");

        await s3.PutBucketAsync(S3AccountRegionalBuckets.CreateRequest(ctx, right));
        ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(s3, right));
        var where = await S3AccountRegionalBuckets.Poll(ctx, () => RegionOf(s3, right), v => v is not null, $"HeadBucket on {right}");
        Ensure(where == ctx.Region, $"the bucket named for {Py.Repr(ctx.Region)} reports Region {Py.Repr(where)}");
    }
}
