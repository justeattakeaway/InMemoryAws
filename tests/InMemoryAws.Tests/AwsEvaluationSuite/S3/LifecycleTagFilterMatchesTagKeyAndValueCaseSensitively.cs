// Translated from behavioral/s3/check_lifecycle_tag_filter_matches_tag_key_and_value_case_sensitively.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-tag-filter-matches-tag-key-and-value-case-sensitively</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTagFilterMatchesTagKeyAndValueCaseSensitively
{
    private const string Rule = "archive-stage-only";

    // Each object carries one tag; only the first spells the filter's key and value exactly.
    private static readonly (string Key, string Tagging)[] Objects =
    [
        ("exact.bin", "Stage=Archive"),
        ("key-lower.bin", "stage=Archive"),
        ("value-lower.bin", "Stage=archive"),
        ("value-longer.bin", "Stage=Archived"),
    ];

    /// <summary>
    /// A lifecycle Tag filter matches an object tag only when key and value are equal exactly: a key or
    /// value differing in case, or a longer value, leaves the object outside the rule.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-tag-filter-matches-tag-key-and-value-case-sensitively")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "lifecycle-tag-case", "sim2real-lctag-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = Rule,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Tag = S3Fidelity.LifecycleTag("Stage", "Archive") },
            Expiration = new LifecycleRuleExpiration { Days = 3 },
        });
        foreach (var (key, tagging) in Objects)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "lifecycle payload", TagSet = S3Fidelity.TagSet(tagging) });
        }

        var stored = new Dictionary<string, List<Dictionary<string, object?>>>(StringComparer.Ordinal);
        foreach (var (key, _) in Objects)
        {
            var tags = await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key });
            stored[key] = [.. (tags.Tagging ?? []).Select(S3Fidelity.Boto)];
        }

        Ensure(Py.Equal(stored["key-lower.bin"], Tags("stage", "Archive")), $"the lower-case key was stored as {Py.Repr(stored["key-lower.bin"])}");
        Ensure(Py.Equal(stored["value-lower.bin"], Tags("Stage", "archive")), $"the lower-case value was stored as {Py.Repr(stored["value-lower.bin"])}");

        await Stamped(ctx, s3, bucket, "exact.bin");
        var rules = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, _) in Objects)
        {
            rules[key] = await RuleOf(s3, bucket, key);
        }

        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["exact.bin"] = Rule,
            ["key-lower.bin"] = null,
            ["value-lower.bin"] = null,
            ["value-longer.bin"] = null,
        };
        Ensure(Py.Equal(rules, want), $"only the exactly tagged object may fall under the rule; HeadObject named {Py.Repr(rules)}");

        var (_, getHeaders) = await S3Fidelity.WithHeaders(s3, async () =>
        {
            using var response = await s3.GetObjectAsync(bucket, "value-lower.bin");
            return response.HttpStatusCode;
        });
        var viaGet = getHeaders.GetValueOrDefault("x-amz-expiration");
        Ensure(viaGet is null, $"GetObject stamped the case-mismatched object: {Py.Repr(viaGet)}");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = "value-lower.bin", Tagging = new Tagging { TagSet = [new Tag { Key = "Stage", Value = "Archive" }] } });
        await Stamped(ctx, s3, bucket, "value-lower.bin");
    }

    private static List<Dictionary<string, object?>> Tags(string key, string value) => [new(StringComparer.Ordinal) { ["Key"] = key, ["Value"] = value }];

    /// <summary><c>_rule_of</c>: the (unquoted) rule id HeadObject's x-amz-expiration names for the key, or null.</summary>
    private static async Task<string?> RuleOf(AmazonS3Client s3, string bucket, string key)
    {
        var header = await S3Fidelity.HeadExpiration(s3, bucket, key);
        if (header is null)
        {
            return null;
        }

        var m = S3Fidelity.ExpirationHeaderForm.Match(header);
        Ensure(m.Success, $"x-amz-expiration is not expiry-date=..., rule-id=...: {Py.Repr(header)}");
        return Uri.UnescapeDataString(m.Groups["rule"].Value);
    }

    /// <summary><c>_stamped</c>: polls until the key carries the rule's expiration.</summary>
    private static async Task Stamped(FidelityContext ctx, AmazonS3Client s3, string bucket, string key)
    {
        var deadline = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var rule = await RuleOf(s3, bucket, key);
            if (rule == Rule)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{key} never carried the tag rule's expiration; last {Py.Repr(rule)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
