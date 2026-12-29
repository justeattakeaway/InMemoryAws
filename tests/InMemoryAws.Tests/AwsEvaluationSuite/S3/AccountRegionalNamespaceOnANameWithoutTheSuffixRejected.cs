// Translated from behavioral/s3/check_account_regional_namespace_on_a_name_without_the_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.account-regional-namespace-on-a-name-without-the-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountRegionalNamespaceOnANameWithoutTheSuffixRejected
{


    /// <summary>
    /// CreateBucket with the account-regional namespace header refuses a name that lacks the
    /// account and Region suffix and creates nothing; the same name in the global namespace is
    /// created and serves an object.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/gpbucketnamespaces.html
    /// </summary>
    [Test]
    [DisplayName("s3.account-regional-namespace-on-a-name-without-the-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-nsbare-");

        // Registered before the refused call so an unexpected acceptance is removed too.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var got = await S3AccountRegionalBuckets.Refused(s3, S3AccountRegionalBuckets.CreateRequest(ctx, bucket));
        var want = ("InvalidNamespaceHeader",
            "The requested bucket name did not include the account-regional namespace suffix, " +
            "but the provided x-amz-bucket-namespace header value is account-regional. Specify " +
            "-[accountId]-[region]-an as the bucket name suffix to create a bucket in your " +
            "account-regional namespace, or remove the header.");
        Ensure(got == want, $"an account-regional create of a name without the suffix answered {S3Fidelity.Repr(got)}");
        var absent = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(absent == 404, $"after the refusal HeadBucket gave {absent}, expected 404");

        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        await S3BucketCompare.Put(s3, bucket, "global.txt", "global namespace"u8.ToArray());
        var body = await S3Fidelity.GetBytes(s3, bucket, "global.txt");
        Ensure(body.AsSpan().SequenceEqual("global namespace"u8), $"the global-namespace bucket returned {Py.Repr(body)}");
    }
}
