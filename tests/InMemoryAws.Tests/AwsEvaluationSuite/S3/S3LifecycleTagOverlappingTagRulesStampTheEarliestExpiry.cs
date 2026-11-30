// Translated from behavioral/s3/check_s3_lifecycle_tag_overlapping_tag_rules_stamp_the_earliest_expiry.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-overlapping-tag-rules-stamp-the-earliest-expiry</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagOverlappingTagRulesStampTheEarliestExpiry
{
    /// <summary>
    /// An object matched by two tag rules is stamped with the rule that expires it SOONER, in either
    /// order: S3 picks the earliest-expiring match regardless of declaration order.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-overlapping-tag-rules-stamp-the-earliest-expiry")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var shortRule = Expiring("short", TagFilter(ShouldDelete()), 3);
        var longRule = Expiring("long", TagFilter(S3Fidelity.LifecycleTag("archive", "yes")), 5);
        await PutObject(s3, bucket, "both", "archive=yes&shouldDelete=true");
        await PutObject(s3, bucket, "long-only", "archive=yes");

        foreach (var order in new[] { new[] { shortRule, longRule }, new[] { longRule, shortRule } })
        {
            var ids = Py.Repr(order.Select(r => r.Id).ToList());
            await PutRules(s3, bucket, order);
            await AwaitRules(s3, bucket, ["long", "short"], $"rules in order {ids}");
            await AwaitRuleId(s3, bucket, "long-only", "long"); // the barrier: the long rule is live
            var header = await AwaitRuleId(s3, bucket, "both", "short");
            Ensure(
                RuleOf(header) == "short",
                $"with rules in order {ids} the doubly-tagged object must be stamped "
                + $"by the EARLIER-expiring rule 'short'; header {Py.Repr(header)}");
        }
    }
}
