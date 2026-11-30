// Translated from behavioral/s3/check_s3_lifecycle_tag_and_tags_stamp_only_objects_carrying_every_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-and-tags-stamp-only-objects-carrying-every-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagAndTagsStampOnlyObjectsCarryingEveryTag
{
    /// <summary>
    /// An And.Tags filter is a conjunction: only an object carrying EVERY listed tag is stamped. Objects
    /// with both tags, only one, or both but outside the prefix probe the conjunction and the And's
    /// Prefix together.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-and-tags-stamp-only-objects-carrying-every-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var team = S3Fidelity.LifecycleTag("team", "orders");
        await PutRules(s3, bucket, Expiring("both-tags", AndFilter("in/", ShouldDelete(), team), 2));
        await AwaitRules(s3, bucket, ["both-tags"], "the And rule is readable");

        (string Key, string Tagging)[] objects =
        [
            ("in/both", "shouldDelete=true&team=orders"),
            ("in/first-only", "shouldDelete=true"),
            ("in/second-only", "team=orders"),
            ("out/both", "shouldDelete=true&team=orders"),
        ];
        foreach (var (key, tagging) in objects)
        {
            await PutObject(s3, bucket, key, tagging);
        }

        await AwaitRuleId(s3, bucket, "in/both", "both-tags");
        var ruleOf = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, _) in objects)
        {
            var header = await Expiration(s3, bucket, key);
            ruleOf[key] = header is not null ? RuleOf(header) : null;
        }

        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["in/both"] = "both-tags",
            ["in/first-only"] = null,
            ["in/second-only"] = null,
            ["out/both"] = null,
        };
        Ensure(Py.Equal(ruleOf, want), $"only the object under the prefix carrying BOTH tags may be stamped; got {Py.Repr(ruleOf)}");
    }
}
