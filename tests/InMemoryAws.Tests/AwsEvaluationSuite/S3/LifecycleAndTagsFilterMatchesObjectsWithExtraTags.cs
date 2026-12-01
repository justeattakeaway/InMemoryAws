// Translated from behavioral/s3/check_lifecycle_and_tags_filter_matches_objects_with_extra_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-and-tags-filter-matches-objects-with-extra-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleAndTagsFilterMatchesObjectsWithExtraTags
{
    private const string Check = "lifecycle-and-tags-filter-matches-objects-with-extra-tags";
    private const int Days = 3;
    private const string RuleId = "env-and-tier";

    /// <summary>
    /// A lifecycle filter of two tags applies to an object carrying both, extra tags or not, and
    /// to no object missing one or holding another value; retagging moves an object in or out.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-and-tags-filter-matches-objects-with-extra-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcextra-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Tags = [S3Fidelity.LifecycleTag("env", "prod"), S3Fidelity.LifecycleTag("tier", "cold")] } },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });

        var tagging = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["exact"] = "env=prod&tier=cold",
            ["superset"] = "env=prod&tier=cold&owner=analytics&stage=raw",
            ["other-value"] = "env=prod&tier=hot&owner=analytics",
            ["missing-one"] = "env=prod&owner=analytics",
        };
        var created = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var (key, tagset) in tagging)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key, TagSet = S3Fidelity.TagSet(tagset) });
            created[key] = S3Fidelity.Utc((await s3.GetObjectMetadataAsync(bucket, key)).LastModified);
        }

        // A new lifecycle configuration takes a while to apply to object reads.
        await Until(ctx, () => Stamp(s3, bucket, "exact"), (Due(created["exact"]), RuleId), "the object carrying exactly the two tags is not stamped");

        var stamps = await Stamps(s3, bucket, tagging.Keys);
        var want = new Dictionary<string, (DateTime, string)?>(StringComparer.Ordinal)
        {
            ["exact"] = (Due(created["exact"]), RuleId),
            ["superset"] = (Due(created["superset"]), RuleId),
            ["other-value"] = null,
            ["missing-one"] = null,
        };
        Ensure(Same(stamps, want), $"only objects holding both tags, extra tags or not, may be stamped; got {Repr(stamps)}");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = "other-value",
            Tagging = new Tagging { TagSet = [S3Fidelity.LifecycleTag("env", "prod"), S3Fidelity.LifecycleTag("tier", "cold"), S3Fidelity.LifecycleTag("owner", "analytics")] },
        });
        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest
        {
            BucketName = bucket,
            Key = "superset",
            Tagging = new Tagging { TagSet = [S3Fidelity.LifecycleTag("env", "prod"), S3Fidelity.LifecycleTag("owner", "analytics"), S3Fidelity.LifecycleTag("stage", "raw")] },
        });

        await Until(ctx, () => Stamp(s3, bucket, "other-value"), (Due(created["other-value"]), RuleId), "an object retagged to hold both tags is not stamped");
        await Until(ctx, () => Stamp(s3, bucket, "superset"), null, "an object retagged without one of the two tags is still stamped");

        var after = await Stamps(s3, bucket, tagging.Keys);
        var wantAfter = new Dictionary<string, (DateTime, string)?>(StringComparer.Ordinal)
        {
            ["exact"] = (Due(created["exact"]), RuleId),
            ["superset"] = null,
            ["other-value"] = (Due(created["other-value"]), RuleId),
            ["missing-one"] = null,
        };
        Ensure(Same(after, wantAfter), $"after retagging, the filter must follow each object's current tags; got {Repr(after)}");
    }

    /// <summary><c>_stamp</c>: (expiry, rule id) from HeadObject's x-amz-expiration, or null when no rule applies.</summary>
    private static async Task<(DateTime When, string Rule)?> Stamp(AmazonS3Client s3, string bucket, string key) =>
        S3Fidelity.ExpirationStamp(await S3Fidelity.HeadExpiration(s3, bucket, key), "x-amz-expiration must read expiry-date=\"...\", rule-id=\"...\"; it");

    private static async Task<Dictionary<string, (DateTime When, string Rule)?>> Stamps(AmazonS3Client s3, string bucket, IEnumerable<string> keys)
    {
        var stamps = new Dictionary<string, (DateTime When, string Rule)?>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            stamps[key] = await Stamp(s3, bucket, key);
        }

        return stamps;
    }

    /// <summary><c>_due</c>: creation time plus the rule's days, rounded up to the next midnight UTC.</summary>
    private static DateTime Due(DateTime created) => S3Fidelity.MidnightAfter(created, Days);

    /// <summary><c>_until</c>: polls <paramref name="probe"/> until it returns <paramref name="want"/>; fails quoting the last answer.</summary>
    private static async Task Until(FidelityContext ctx, Func<Task<(DateTime When, string Rule)?>> probe, (DateTime When, string Rule)? want, string what)
    {
        var deadline = Math.Max(30.0, Math.Min(300.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await probe();
            if (seen == want)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what}: still {S3Fidelity.ReprStamp(seen)}, wanted {S3Fidelity.ReprStamp(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static bool Same(Dictionary<string, (DateTime When, string Rule)?> got, Dictionary<string, (DateTime, string)?> want) =>
        got.Count == want.Count && got.All(e => want.TryGetValue(e.Key, out var w) && e.Value == w);

    private static string Repr(Dictionary<string, (DateTime When, string Rule)?> stamps) =>
        "{" + string.Join(", ", stamps.Select(e => $"{Py.Repr(e.Key)}: {S3Fidelity.ReprStamp(e.Value)}")) + "}";
}
