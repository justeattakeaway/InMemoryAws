// Translated from behavioral/s3/check_s3_lifecycle_tag_non_positive_expiration_days_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-non-positive-expiration-days-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagNonPositiveExpirationDaysRejected
{
    /// <summary>
    /// Expiration.Days of 0 or -1 is refused InvalidArgument, with the exact validator message. The
    /// one-day boundary is the minimum accepted; a refused put leaves the stored configuration
    /// unchanged, for both the zero and the negative day value.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-non-positive-expiration-days-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        const string expectedMessage = "'Days' for Expiration action must be a positive integer";
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Expiring("one-day", TagFilter(ShouldDelete()), 1));

        // Break exactly one thing.
        var (code, message) = await Error(() => PutRules(s3, bucket, Expiring("zero-day", TagFilter(ShouldDelete()), 0)), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(code == "InvalidArgument", $"Expiration.Days = 0 must be refused InvalidArgument; got {Py.Repr(code)}");
        Ensure(message == expectedMessage, message ?? "None");
        await AssertUntouched(s3, bucket, before);

        (code, message) = await Error(() => PutRules(s3, bucket, Expiring("minus-day", TagFilter(ShouldDelete()), -1)), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(code == "InvalidArgument", $"Expiration.Days = -1 must be refused InvalidArgument; got {Py.Repr(code)}");
        Ensure(message == expectedMessage, message ?? "None");
        await AssertUntouched(s3, bucket, before);
    }
}
