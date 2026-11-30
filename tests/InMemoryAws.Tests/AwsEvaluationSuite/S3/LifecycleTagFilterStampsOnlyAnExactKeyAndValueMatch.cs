// Translated from behavioral/s3/check_lifecycle_tag_filter_stamps_only_an_exact_key_and_value_match.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-tag-filter-stamps-only-an-exact-key-and-value-match</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTagFilterStampsOnlyAnExactKeyAndValueMatch
{
    private const string Check = "lifecycle-tag-filter-stamps-only-an-exact-key-and-value-match";
    private const string Rule = "retire-archived";
    private static readonly System.Text.RegularExpressions.Regex RuleIdPattern = new("rule-id=\"([^\"]*)\"");

    // Object key -> its tag set, URL-encoded as PutObject's Tagging takes it.
    private static readonly (string Key, string Tagging)[] Objects =
    [
        ("exact", "Stage=Archive"),
        ("key-lowercase", "stage=Archive"),
        ("value-lowercase", "Stage=archive"),
        ("value-longer", "Stage=Archived"),
        ("value-shorter", "Stage=Arch"),
    ];

    /// <summary>
    /// A lifecycle Tag filter applies only to objects whose tag matches its key and value exactly,
    /// letter case included: a differently cased key or value, or a longer or shorter value, misses.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-tag-filter-stamps-only-an-exact-key-and-value-match")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lctx-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = Rule,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Tag = S3Fidelity.LifecycleTag("Stage", "Archive") },
            Expiration = new LifecycleRuleExpiration { Days = 30 },
        });
        foreach (var (key, tagging) in Objects)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key, TagSet = S3Fidelity.TagSet(tagging) });
        }

        await AwaitRule(ctx, s3, bucket, "exact");
        var stamped = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, _) in Objects)
        {
            stamped[key] = await RuleOf(s3, bucket, key);
        }

        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["exact"] = Rule,
            ["key-lowercase"] = null,
            ["value-lowercase"] = null,
            ["value-longer"] = null,
            ["value-shorter"] = null,
        };
        Ensure(Py.Equal(stamped, want), $"only the object tagged exactly Stage=Archive should be stamped; HeadObject read {Py.Repr(stamped)}");

        var tagSets = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var key in new[] { "key-lowercase", "value-lowercase" })
        {
            var tags = await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key });
            tagSets[key] = (tags.Tagging ?? []).Select(S3Fidelity.Boto).ToList();
        }

        var wantTags = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["key-lowercase"] = new List<Dictionary<string, object?>> { S3Fidelity.Boto(new Tag { Key = "stage", Value = "Archive" }) },
            ["value-lowercase"] = new List<Dictionary<string, object?>> { S3Fidelity.Boto(new Tag { Key = "Stage", Value = "archive" }) },
        };
        Ensure(Py.Equal(tagSets, wantTags), $"each object keeps the tag case it was written with; read {Py.Repr(tagSets)}");

        // Retagging the near miss to the exact tag brings it under the rule.
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = "key-lowercase", Tagging = new Tagging { TagSet = [new Tag { Key = "Stage", Value = "Archive" }] } });
        await AwaitRule(ctx, s3, bucket, "key-lowercase");
        var unchanged = await RuleOf(s3, bucket, "value-lowercase");
        Ensure(unchanged is null, $"the untouched near miss must stay unstamped; it names {Py.Repr(unchanged)}");
    }

    /// <summary><c>_rule_of</c>: the rule id HeadObject's x-amz-expiration names for the key, or null when none applies.</summary>
    private static async Task<string?> RuleOf(AmazonS3Client s3, string bucket, string key)
    {
        var header = await S3Fidelity.HeadExpiration(s3, bucket, key);
        if (header is null)
        {
            return null;
        }

        var m = RuleIdPattern.Match(header);
        Ensure(m.Success, $"x-amz-expiration should carry a rule-id; got {Py.Repr(header)}");
        return m.Groups[1].Value;
    }

    /// <summary><c>_await_rule</c>: polls HeadObject until the key is stamped by the rule.</summary>
    private static async Task AwaitRule(FidelityContext ctx, AmazonS3Client s3, string bucket, string key)
    {
        var deadline = Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await RuleOf(s3, bucket, key);
            if (seen == Rule)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{Py.Repr(key)} was never stamped by {Py.Repr(Rule)}; last rule id {Py.Repr(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
