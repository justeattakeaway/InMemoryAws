// Translated from behavioral/s3/check_s3_lifecycle_tag_duplicate_rule_ids_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-duplicate-rule-ids-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagDuplicateRuleIdsRejected
{
    private const string Check = "s3-lifecycle-tag-duplicate-rule-ids-rejected";

    /// <summary>
    /// Two rules sharing one ID are refused InvalidArgument with the exact message. The refusal
    /// disturbs neither the stored configuration nor the tag rule's live expiration stamping on an
    /// object that already carries the matching tag.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-duplicate-rule-ids-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx, Check);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(
            s3,
            bucket,
            Expiring("tag-rule", TagFilter(ShouldDelete()), 1),
            Expiring("prefix-rule", PrefixFilter("a/"), 2));

        // The tag rule is live, not merely stored: tag an object and wait for the independent
        // HeadObject view to attribute its expiration to "tag-rule".
        const string key = "tagged";
        await PutObject(s3, bucket, key, "shouldDelete=true");
        var stampBefore = await Poll(
            () => Expiration(s3, bucket, key),
            exp => exp is not null && exp.Contains("rule-id=\"tag-rule\"", StringComparison.Ordinal),
            "the tag rule stamps the tagged object's expiration");

        // Break exactly one thing.
        var got = await Error(
            () => PutRules(s3, bucket, Expiring("same", TagFilter(ShouldDelete()), 1), Expiring("same", PrefixFilter("a/"), 2)),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            got == ("InvalidArgument", "Rule ID must be unique. Found same ID for more than one rule"),
            $"two rules with one ID must be refused InvalidArgument with that exact message; got {S3Fidelity.Repr(got)}");
        await AssertUntouched(s3, bucket, before);

        // And the live enforcement view, not just the document, is untouched: three consecutive reads
        // of the tagged object's expiration still name "tag-rule" (a freeze detector, no timing guess).
        for (var i = 0; i < 3; i++)
        {
            var stampAfter = await Expiration(s3, bucket, key);
            Ensure(
                stampAfter == stampBefore,
                "the refused put must leave the tag rule's live expiration stamping untouched; it was "
                + $"{Py.Repr(stampBefore)} and is now {Py.Repr(stampAfter)}");
        }
    }
}
