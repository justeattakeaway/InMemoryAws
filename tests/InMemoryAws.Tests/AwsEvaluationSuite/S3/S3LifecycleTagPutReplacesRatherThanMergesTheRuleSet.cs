// Translated from behavioral/s3/check_s3_lifecycle_tag_put_replaces_rather_than_merges_the_rule_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-put-replaces-rather-than-merges-the-rule-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagPutReplacesRatherThanMergesTheRuleSet
{
    /// <summary>
    /// A second PutBucketLifecycleConfiguration replaces the whole rule set: only the prefix rule
    /// remains, and the object the dropped tag rule had stamped loses its x-amz-expiration header.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-put-replaces-rather-than-merges-the-rule-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var tagRule = Expiring("tag-rule", TagFilter(ShouldDelete()), 1);
        var prefixRule = Expiring("prefix-rule", PrefixFilter("logs/"), 7);
        await PutRules(s3, bucket, tagRule, prefixRule);
        await AwaitRules(s3, bucket, ["prefix-rule", "tag-rule"], "both rules readable");
        await PutObject(s3, bucket, "tagged", "shouldDelete=true");
        await PutObject(s3, bucket, "logs/a");
        await AwaitRuleId(s3, bucket, "tagged", "tag-rule");

        await PutRules(s3, bucket, prefixRule);
        var stored = await AwaitRules(s3, bucket, ["prefix-rule"], "the replacement holds only the prefix rule");
        Ensure(
            Py.Equal(stored, Want(prefixRule)),
            $"the second put must REPLACE the document, leaving only {Py.Repr(S3Fidelity.Boto(prefixRule))}; read {Py.Repr(stored)}");
        await AwaitRuleId(s3, bucket, "logs/a", "prefix-rule"); // the surviving rule is live
        var lost = await Poll(() => Expiration(s3, bucket, "tagged"), h => h is null, "the removed tag rule stops stamping its object");
        Ensure(lost is null, $"the replaced-away tag rule must no longer stamp its object; got {Py.Repr(lost)}");
    }
}
