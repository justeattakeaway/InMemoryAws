// Translated from behavioral/s3/check_s3_lifecycle_tag_legacy_prefix_rule_beside_a_filter_rule_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-legacy-prefix-rule-beside-a-filter-rule-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagLegacyPrefixRuleBesideAFilterRuleRejected
{
    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MixedMessage = "Filter element can only be used in Lifecycle V2.";

    /// <summary>
    /// A lifecycle document mixing a top-level-Prefix (V1) rule with a Filter (V2) rule is refused
    /// InvalidRequest and leaves the stored rules intact; each kind alone is accepted and reads back.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-legacy-prefix-rule-beside-a-filter-rule-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
#pragma warning disable CS0618 // The legacy rule-level Prefix is the point of the check.
        var legacy = new LifecycleRule { Id = "legacy", Status = LifecycleRuleStatus.Enabled, Prefix = "old/", Expiration = new LifecycleRuleExpiration { Days = 4 } };
#pragma warning restore CS0618
        var modern = Expiring("modern", TagFilter(ShouldDelete()), 1);

        // Control 1: the V1 document alone round-trips, with no Filter invented.
        await PutRules(s3, bucket, legacy);
        var stored = await AwaitRules(s3, bucket, ["legacy"], "the legacy rule is readable");
        Ensure(Py.Equal(stored, Want(legacy)), $"a legacy rule must read back with its top-level Prefix and no Filter; read {Py.Repr(stored)}");

        // Control 2: the V2 tag rule alone replaces it.
        await PutRules(s3, bucket, modern);
        stored = await AwaitRules(s3, bucket, ["modern"], "the tag rule replaced the legacy one");
        Ensure(Py.Equal(stored, Want(modern)), $"the Filter-only document must read back unchanged; read {Py.Repr(stored)}");

        var (code, message) = await Error(() => PutRules(s3, bucket, legacy, modern));
        Ensure(
            code == "InvalidRequest",
            "a document mixing a top-level-Prefix rule and a Filter rule must be refused "
            + $"InvalidRequest; got {Py.Repr(code)}");
        Ensure(
            message == MixedMessage,
            $"the InvalidRequest refusal must carry the exact message {Py.Repr(MixedMessage)}; got {Py.Repr(message)}");

        // Polled: reads are not monotonic on real AWS, so one read can still return the legacy document
        // this bucket held two puts ago. An emulator that STORED the mixture never converges here.
        var after = await Poll(
            () => SortedRules(s3, bucket),
            rules => Py.Equal(rules, Want(modern)),
            "the stored configuration settles on the tag rule alone");
        Ensure(Py.Equal(after, Want(modern)), $"the refused mixture must leave the stored tag rule untouched; it reads {Py.Repr(after)}");
    }
}
