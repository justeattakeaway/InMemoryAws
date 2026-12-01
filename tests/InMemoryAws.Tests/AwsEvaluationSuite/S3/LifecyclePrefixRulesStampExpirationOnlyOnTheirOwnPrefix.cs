// Translated from behavioral/s3/check_lifecycle_prefix_rules_stamp_expiration_only_on_their_own_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-prefix-rules-stamp-expiration-only-on-their-own-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecyclePrefixRulesStampExpirationOnlyOnTheirOwnPrefix
{
    private const string Check = "lifecycle-prefix-rules-stamp-expiration-only-on-their-own-prefix";

    private static readonly (string Id, string Prefix, int Days)[] Rules = [("retire-reports", "reports/", 2), ("retire-scratch", "scratch/", 6)];
    private static readonly (string Key, string? RuleId)[] Keys = [("reports/q1.csv", "retire-reports"), ("scratch/tmp.bin", "retire-scratch"), ("archive/keep.txt", null)];

    /// <summary>
    /// Two lifecycle rules with separate prefix filters each stamp their own rule id and expiry date
    /// on objects under their prefix only, and an object under neither prefix gets no expiration.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-prefix-rules-stamp-expiration-only-on-their-own-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcpfx-");

        foreach (var (key, _) in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"payload of {key}" });
        }

        await S3Fidelity.PutLifecycle(s3, bucket, [.. Rules.Select(r => new LifecycleRule
        {
            Id = r.Id,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = r.Prefix },
            Expiration = new LifecycleRuleExpiration { Days = r.Days },
        })]);
        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var got = stored.ToDictionary(
            r => (string)r["ID"]!,
            r => (object?)(((Dictionary<string, object?>)r["Filter"]!).GetValueOrDefault("Prefix"), ((Dictionary<string, object?>)r["Expiration"]!).GetValueOrDefault("Days")),
            StringComparer.Ordinal);
        var want = Rules.ToDictionary(r => r.Id, r => (object?)(r.Prefix, r.Days), StringComparer.Ordinal);
        Ensure(Py.Equal(got, want), $"GetBucketLifecycleConfiguration returned {Py.Repr(got)}, expected {Py.Repr(want)}");

        var budget = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0));
        foreach (var (key, ruleId) in Keys)
        {
            if (ruleId is null)
            {
                continue;
            }

            var header = await ExpirationOf(s3, bucket, key, budget);
            var match = S3Fidelity.ExpirationHeaderForm.Match(header);
            Ensure(match.Success, $"Expiration header of {Py.Repr(key)} is {Py.Repr(header)}, not expiry-date/rule-id form");
            Ensure(match.Groups["rule"].Value == ruleId, $"{Py.Repr(key)} is stamped by rule {Py.Repr(match.Groups["rule"].Value)}, expected {Py.Repr(ruleId)}");
            var lastModified = S3Fidelity.Utc((await s3.GetObjectMetadataAsync(bucket, key)).LastModified);
            var stamped = S3Fidelity.ExpirationStamp(header)!.Value.When;
            var days = Rules.Single(r => r.Id == ruleId).Days;
            var expected = S3Fidelity.NextMidnightAfter(lastModified, days);
            Ensure(
                stamped == expected,
                $"{Py.Repr(key)} expires {stamped:O}, expected {expected:O} ({days} days after {lastModified:O}, rounded to midnight UTC)");
        }

        var outside = await S3Fidelity.HeadExpiration(s3, bucket, "archive/keep.txt");
        Ensure(outside is null, $"an object under neither prefix carries Expiration {Py.Repr(outside)}");
    }

    /// <summary><c>_expiration_of</c>: the Expiration header HeadObject returns for the key once the rules apply to it.</summary>
    private static async Task<string> ExpirationOf(AmazonS3Client s3, string bucket, string key, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            if (await S3Fidelity.HeadExpiration(s3, bucket, key) is { Length: > 0 } value)
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"HeadObject on {Py.Repr(key)} carried no Expiration within {budgetS:F0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
