// Translated from behavioral/s3/check_lifecycle_single_tag_filter_with_abort_multipart_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-single-tag-filter-with-abort-multipart-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleSingleTagFilterWithAbortMultipartRejected
{
    private const string Check = "lifecycle-single-tag-filter-with-abort-multipart-rejected";

    /// <summary>
    /// A rule whose filter is a single object tag may expire objects but may not abort incomplete
    /// multipart uploads; that rule is refused and the bucket keeps its previous configuration.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-single-tag-filter-with-abort-multipart-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lct");

        // Legal neighbours: the same tag filter with an expiration, and an abort scoped by prefix.
        LifecycleRule[] control =
        [
            new() { Id = "tag-expire", Status = LifecycleRuleStatus.Enabled, Filter = TagFilter(), Expiration = new LifecycleRuleExpiration { Days = 30 } },
            new() { Id = "prefix-abort", Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter { Prefix = "staging/" }, AbortIncompleteMultipartUpload = Abort() },
        ];
        await S3Fidelity.PutLifecycle(s3, bucket, control);
        var stored = await SettledRuleIds(ctx, s3, bucket, ["prefix-abort", "tag-expire"]);
        Ensure(stored.SequenceEqual(["prefix-abort", "tag-expire"]), $"control rules stored as {Py.Repr(stored)}");

        LifecycleRule[] refused =
        [
            .. control,
            new() { Id = "tag-abort", Status = LifecycleRuleStatus.Enabled, Filter = TagFilter(), AbortIncompleteMultipartUpload = Abort() },
        ];
        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycle(s3, bucket, refused), "the call was expected to be refused but succeeded");
        (string?, string?) expected = ("InvalidRequest", "AbortIncompleteMultipartUpload cannot be specified with Tags.");
        Ensure(got == expected, $"a single-tag filter with an abort action gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(expected)}");

        var after = await RuleIds(s3, bucket);
        Ensure(after.SequenceEqual(["prefix-abort", "tag-expire"]), $"the refused put changed the stored rules to {Py.Repr(after)}");

        // Restore: dropping the tag filter from the abort rule makes the same rule set acceptable.
        LifecycleRule[] fixedRules =
        [
            .. control,
            new() { Id = "tag-abort", Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter { Prefix = "uploads/" }, AbortIncompleteMultipartUpload = Abort() },
        ];
        await S3Fidelity.PutLifecycle(s3, bucket, fixedRules);
        var final = await SettledRuleIds(ctx, s3, bucket, ["prefix-abort", "tag-abort", "tag-expire"]);
        Ensure(final.SequenceEqual(["prefix-abort", "tag-abort", "tag-expire"]), $"the prefix-scoped abort rule was not stored; rules are {Py.Repr(final)}");
    }

    private static LifecycleFilter TagFilter() => new() { Tag = S3Fidelity.LifecycleTag("retention", "short") };

    private static LifecycleRuleAbortIncompleteMultipartUpload Abort() => new() { DaysAfterInitiation = 3 };

    private static async Task<List<string>> RuleIds(IAmazonS3 s3, string bucket)
    {
        var (rules, _) = await S3Fidelity.LifecycleRules(s3, bucket);
        return [.. (rules ?? []).Select(r => (string)r["ID"]!).Order(StringComparer.Ordinal)];
    }

    /// <summary><c>_settled_rule_ids</c>: polls the stored rule IDs until they equal <paramref name="want"/>.</summary>
    private static async Task<List<string>> SettledRuleIds(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] want)
    {
        var deadline = Math.Max(15.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await RuleIds(s3, bucket);
            if (got.SequenceEqual(want) || clock.Elapsed.TotalSeconds > deadline)
            {
                return got;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
