// Translated from behavioral/s3/check_s3_lifecycle_tag_tag_filter_key_over_128_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-tag-filter-key-over-128-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagTagFilterKeyOver128CharactersRejected
{
    /// <summary>
    /// A lifecycle tag filter's Key over 128 characters is refused; 128 round-trips unchanged. S3
    /// lifecycle tag filters share the object-tag Key ceiling (1-128 characters).
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-tag-filter-key-over-128-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, "true");

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Expiring("k128", TagFilter(S3Fidelity.LifecycleTag(new string('k', 128), "v")), 1));

        // Break exactly one thing.
        var got = await Error(
            () => PutRules(s3, bucket, Expiring("k129", TagFilter(S3Fidelity.LifecycleTag(new string('k', 129), "v")), 1)),
            "the call succeeded; real AWS rejects it, so there is no error");
        (string?, string?) want = ("InvalidRequest", "A Tag's Key must be a length between 1 and 128.");
        Ensure(got == want, $"a 129-character tag-filter Key must be refused with {S3Fidelity.Repr(want)}; got {S3Fidelity.Repr(got)}");
        await AssertUntouched(s3, bucket, before);
    }
}
