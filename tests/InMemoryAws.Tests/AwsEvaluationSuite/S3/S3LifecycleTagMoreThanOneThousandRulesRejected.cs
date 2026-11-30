// Translated from behavioral/s3/check_s3_lifecycle_tag_more_than_one_thousand_rules_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-more-than-one-thousand-rules-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagMoreThanOneThousandRulesRejected
{
    /// <summary>
    /// 1001 lifecycle rules are refused MalformedXML; 1000 are accepted and read back in full. The
    /// refused put leaves the stored configuration untouched.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-more-than-one-thousand-rules-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Rules(999));

        // Break exactly one thing.
        var (code, message) = await Error(() => PutRules(s3, bucket, Rules(1000)), "the call succeeded where real AWS rejects it");
        Ensure(code == "MalformedXML", $"a 1001-rule configuration must be refused MalformedXML; got {Py.Repr(code)}");
        Ensure(message == S3Fidelity.SchemaRefusalMessage, $"MalformedXML must carry S3's own message; got {Py.Repr(message)}");
        await AssertUntouched(s3, bucket, before);
    }

    /// <summary>The tag rule, then <c>p0000</c>..: one prefix rule for each of <paramref name="prefixRules"/>.</summary>
    private static LifecycleRule[] Rules(int prefixRules) =>
    [
        Expiring("expire-tagged", TagFilter(ShouldDelete()), 1),
        .. Enumerable.Range(0, prefixRules).Select(i => Expiring($"p{i:D4}", PrefixFilter($"p{i:D4}/"), 1)),
    ];
}
