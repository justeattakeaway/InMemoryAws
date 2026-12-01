// Translated from behavioral/s3/check_s3_website_hosting_get_rejected_with_no_such_bucket_for_a_missing_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-get-rejected-with-no-such-bucket-for-a-missing-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingGetRejectedWithNoSuchBucketForAMissingBucket
{
    private const string Check = "s3-website-hosting-get-rejected-with-no-such-bucket-for-a-missing-bucket";
    private static readonly (string?, string?) NoSuchBucket = ("NoSuchBucket", "The specified bucket does not exist");
    private static readonly (string?, string?) NoWebsiteConfiguration = ("NoSuchWebsiteConfiguration", NoWebsiteConfigurationMessage);

    /// <summary>
    /// GetBucketWebsite on a bucket that does not exist is NoSuchBucket, not NoSuchWebsiteConfiguration,
    /// so the two absences stay distinguishable; graded beside an existing unconfigured bucket that must
    /// answer the other code with its own message.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-get-rejected-with-no-such-bucket-for-a-missing-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var real = await AclBucket(ctx, "sim2real-scn-web-", Check);
        var missing = real + "-absent";

        var err = await WebsiteRefusal(ctx, missing);
        Ensure(err == NoSuchBucket, $"GetBucketWebsite on the nonexistent bucket {Py.Repr(missing)} must be {Repr(NoSuchBucket)}; got {Repr(err)}");
        var control = await WebsiteRefusal(ctx, real);
        Ensure(
            control == NoWebsiteConfiguration,
            $"the control — an existing bucket with no website — must answer {Repr(NoWebsiteConfiguration)}; got {Repr(control)}");
    }
}
