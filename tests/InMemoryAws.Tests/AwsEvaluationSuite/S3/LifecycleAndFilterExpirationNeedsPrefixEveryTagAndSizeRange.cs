// Translated from behavioral/s3/check_lifecycle_and_filter_expiration_needs_prefix_every_tag_and_size_range.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-and-filter-expiration-needs-prefix-every-tag-and-size-range</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleAndFilterExpirationNeedsPrefixEveryTagAndSizeRange
{
    private const string Check = "lifecycle-and-filter-expiration-needs-prefix-every-tag-and-size-range";
    private const string RuleId = "and-of-four";
    private const int Days = 3;

    /// <summary>
    /// A lifecycle And filter of a prefix, two tags and a size range applies only to objects that
    /// meet every predicate: HeadObject reports the rule's expiry on those, extra tags do not matter,
    /// and an object missing any one predicate carries no x-amz-expiration.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-and-filter-expiration-needs-prefix-every-tag-and-size-range")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcand-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter
            {
                And = new LifecycleRuleAndOperator
                {
                    Prefix = "batch/",
                    Tags = [S3Fidelity.LifecycleTag("team", "red"), S3Fidelity.LifecycleTag("stage", "raw")],
                    ObjectSizeGreaterThan = 8,
                    ObjectSizeLessThan = 64,
                },
            },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });

        var stored = (await S3Fidelity.PollLifecycleRules(
            s3, bucket, r => r is List<Dictionary<string, object?>> rules && rules.Select(x => x["ID"]).SequenceEqual([RuleId]), Seconds(ctx, 30.0))) as List<Dictionary<string, object?>>;
        Ensure(stored is not null && stored.Select(r => r["ID"]).SequenceEqual([RuleId]), $"lifecycle rules read back as {Py.Repr(stored)}");
        var and = (Dictionary<string, object?>)((Dictionary<string, object?>)stored[0]["Filter"]!)["And"]!;
        Ensure(Py.Equal(and["ObjectSizeGreaterThan"], 8L), $"stored filter {Py.Repr(stored[0])}");
        Ensure(Py.Equal(and["ObjectSizeLessThan"], 64L), $"stored filter {Py.Repr(stored[0])}");

        // The expiration an object carries is decided when it is written, and the evaluator may hold
        // a new configuration later than GET returns it: write fresh matching objects until one is
        // stamped, so the absences below are measured against a configuration known to be in force.
        var deadline = Seconds(ctx, 30.0);
        var clock = FidelityTime.StartNew();
        var n = 0;
        (DateTime When, string Rule)? got = null;
        while (clock.Elapsed.TotalSeconds < deadline)
        {
            n++;
            var key = $"batch/ready-{n.ToString("000", CultureInfo.InvariantCulture)}";
            await Put(s3, bucket, key, 16, "team=red&stage=raw");
            (_, got) = await Stamp(s3, bucket, key);
            if (got is not null)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(got is not null && got.Value.Rule == RuleId, $"no fully matching object was stamped by {Py.Repr(RuleId)} after {n} writes; last {S3Fidelity.ReprStamp(got)}");

        await Put(s3, bucket, "batch/match", 16, "team=red&stage=raw");
        await Put(s3, bucket, "batch/extra-tag", 16, "team=red&stage=raw&owner=ops");
        await Put(s3, bucket, "batch/one-tag", 16, "team=red");
        await Put(s3, bucket, "batch/other-value", 16, "team=red&stage=cooked");
        await Put(s3, bucket, "elsewhere/match", 16, "team=red&stage=raw");
        await Put(s3, bucket, "batch/too-small", 4, "team=red&stage=raw");
        await Put(s3, bucket, "batch/too-large", 100, "team=red&stage=raw");

        foreach (var key in new[] { "batch/match", "batch/extra-tag" })
        {
            var (head, stamp) = await Stamp(s3, bucket, key);
            var want = (S3Fidelity.MidnightAfter(head.LastModified, Days), RuleId);
            Ensure(stamp == want, $"{Py.Repr(key)} meets every predicate; expected expiration {S3Fidelity.ReprStamp(want)}, got {S3Fidelity.ReprStamp(stamp)}");
        }

        var misses = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["batch/one-tag"] = "lacks the stage tag",
            ["batch/other-value"] = "has stage=cooked, not stage=raw",
            ["elsewhere/match"] = "is outside the batch/ prefix",
            ["batch/too-small"] = "is 4 bytes, not above 8",
            ["batch/too-large"] = "is 100 bytes, not below 64",
        };
        var stamped = new List<(string Key, string? Header)>();
        foreach (var key in misses.Keys)
        {
            var (head, stamp) = await Stamp(s3, bucket, key);
            if (stamp is not null)
            {
                stamped.Add((key, head.Expiration));
            }
        }

        Ensure(
            stamped.Count == 0,
            "objects failing one And predicate carry x-amz-expiration: " + string.Join("; ", stamped.Select(s => $"{s.Key} ({misses[s.Key]}): {Py.Repr(s.Header)}")));
    }

    /// <summary><c>_seconds</c>: a wait bound inside the check's remaining time, keeping room for teardown.</summary>
    private static double Seconds(FidelityContext ctx, double floor) => Math.Max(floor, ctx.TimeLeftSeconds - 60.0);

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, int size, string tagging) =>
        s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(S3Fidelity.Repeat('q', size)),
            TagSet = S3Fidelity.TagSet(tagging),
        });

    /// <summary><c>_stamp</c>: HeadObject and the (expiry, rule id) of its x-amz-expiration, or null when no rule applies.</summary>
    private static async Task<((DateTime LastModified, string? Expiration) Head, (DateTime When, string Rule)? Stamp)> Stamp(AmazonS3Client s3, string bucket, string key)
    {
        var (lastModified, expiration, _) = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
        return ((lastModified, expiration), S3Fidelity.ExpirationStamp(expiration, $"x-amz-expiration on {Py.Repr(key)}"));
    }
}
