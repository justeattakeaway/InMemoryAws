// Translated from behavioral/s3/check_s3_lifecycle_tag_tag_value_over_256_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-tag-value-over-256-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagTagValueOver256CharactersRejected
{
    /// <summary>
    /// A tag filter whose Value is 257 characters is refused InvalidRequest with an exact message.
    /// Lifecycle tag filters share the object-tag Value limit of 0-256 characters, enforced on the
    /// rule document itself; a 256-character value is accepted and read back whole.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-tag-value-over-256-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Expiring("v256", TagFilter(S3Fidelity.LifecycleTag("k", new string('v', 256))), 1));

        // Break exactly one thing.
        var got = await Error(
            () => PutRules(s3, bucket, Expiring("v257", TagFilter(S3Fidelity.LifecycleTag("k", new string('v', 257))), 1)),
            "the call succeeded; real AWS rejects it, so there is no error code");
        const string expectedMessage = "A Tag's Value must be a length between 0 and 256.";
        Ensure(
            got == ("InvalidRequest", expectedMessage),
            $"a 257-character tag-filter Value must be refused InvalidRequest with message "
            + $"{Py.Repr(expectedMessage)}; got {S3Fidelity.Repr(got)}");
        await AssertUntouched(s3, bucket, before);
    }
}
