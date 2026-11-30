// Translated from behavioral/s3/check_s3_lifecycle_tag_bucket_walk_finds_only_the_bucket_with_a_tag_filtered_expiration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-bucket-walk-finds-only-the-bucket-with-a-tag-filtered-expiration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagBucketWalkFindsOnlyTheBucketWithATagFilteredExpiration
{
    /// <summary>
    /// Walking four buckets selects only the one whose EXPIRATION rule filters by tag, and its days.
    /// Decoys are a prefix expiration, a tag-filtered transition, and an unconfigured bucket, which
    /// alone must refuse the read with NoSuchLifecycleConfiguration.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-bucket-walk-finds-only-the-bucket-with-a-tag-filtered-expiration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var prefix = FidelityContext.UniqueName("sim2real-scn-lcw-");
        var buckets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var role in new[] { "tagexp", "prefixexp", "tagtrans", "bare" })
        {
            buckets[role] = await NewBucket(ctx, prefix: $"{prefix}-{role}-");
        }

        (string Role, LifecycleRule[] Rules)[] configs =
        [
            ("tagexp", [Expiring("expire-tagged", TagFilter(ShouldDelete()), 1)]),
            ("prefixexp", [Expiring("expire-logs", PrefixFilter("logs/"), 1)]),
            ("tagtrans", [new LifecycleRule
            {
                Id = "archive-tagged",
                Status = LifecycleRuleStatus.Enabled,
                Filter = TagFilter(ShouldDelete()),
                Transitions = [new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.Glacier }],
            }]),
        ];
        foreach (var (role, rules) in configs)
        {
            await PutRules(s3, buckets[role], rules);
            await AwaitRules(s3, buckets[role], rules.Select(r => r.Id), $"{role} rules readable");
        }

        var listed = (await S3CoreFidelity.ListBucketNames(s3, prefix)).Order(StringComparer.Ordinal).ToList();
        var created = buckets.Values.Order(StringComparer.Ordinal).ToList();
        Ensure(
            listed.SequenceEqual(created),
            $"ListBuckets scoped to {Py.Repr(prefix)} must return exactly the four buckets created; got {Py.Repr(listed)}");

        var answers = new List<(string, string?, string?, int)>();
        var unconfigured = new List<string>();
        foreach (var name in listed)
        {
            var body = await Read(s3, name);
            if ((string?)body.GetValueOrDefault("_error") == "NoSuchLifecycleConfiguration")
            {
                unconfigured.Add(name);
                continue;
            }

            foreach (var rule in RulesOf(body))
            {
                var filter = rule.GetValueOrDefault("Filter") as Dictionary<string, object?> ?? [];
                var tags = filter.GetValueOrDefault("Tag") is Dictionary<string, object?> tag
                    ? [tag]
                    : ((filter.GetValueOrDefault("And") as Dictionary<string, object?>)?.GetValueOrDefault("Tags") as List<object?> ?? []).Cast<Dictionary<string, object?>>().ToList();
                if ((rule.GetValueOrDefault("Expiration") as Dictionary<string, object?>)?.GetValueOrDefault("Days") is int days && tags.Count > 0)
                {
                    answers.Add((name, (string?)tags[0]["Key"], (string?)tags[0]["Value"], days));
                }
            }
        }

        Ensure(
            unconfigured.SequenceEqual([buckets["bare"]]),
            "exactly the unconfigured bucket must refuse the read NoSuchLifecycleConfiguration; refused: "
            + Py.Repr(unconfigured));
        Ensure(
            answers.SequenceEqual([(buckets["tagexp"], "shouldDelete", "true", 1)]),
            "the derivation must select only the tag-filtered EXPIRATION, answering its tag and period; "
            + $"it selected {Py.Repr(answers)}");
    }
}
