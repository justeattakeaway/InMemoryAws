// Translated from behavioral/s3/check_lifecycle_object_size_range_excludes_both_bounds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-object-size-range-excludes-both-bounds</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleObjectSizeRangeExcludesBothBounds
{
    private const string Check = "lifecycle-object-size-range-excludes-both-bounds";
    private const int Low = 10;
    private const int High = 20;

    /// <summary>
    /// ObjectSizeGreaterThan and ObjectSizeLessThan are strict: with a 10..20 byte range, objects of
    /// 11 and 19 bytes get the rule's x-amz-expiration and objects of exactly 10 and 20 bytes get none.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-object-size-range-excludes-both-bounds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcsz-");
        var rule = new LifecycleRule
        {
            Id = "size-window",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High } },
            Expiration = new LifecycleRuleExpiration { Days = 9 },
        };
        await S3Fidelity.PutLifecycle(s3, bucket, rule);

        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => r is List<Dictionary<string, object?>> { Count: > 0 }, Bound(ctx, 30.0));
        var rules = read as List<Dictionary<string, object?>>;
        Ensure(rules is { Count: > 0 } && Py.Equal(rules[0]["Filter"], S3Fidelity.Boto(rule)["Filter"]), $"stored rules {Py.Repr(rules)}");

        // Each object's expiration is fixed at write time; keep writing in-range objects until the
        // rule stamps one, so a missing stamp at a bound cannot be a configuration not yet in force.
        var until = Bound(ctx, 30.0);
        var clock = FidelityTime.StartNew();
        var tries = 0;
        string? seen = null;
        while (clock.Elapsed.TotalSeconds < until)
        {
            tries++;
            var key = $"warm/{tries.ToString("000", CultureInfo.InvariantCulture)}";
            await Put(s3, bucket, key, 15);
            seen = await RuleOf(s3, bucket, key);
            if (seen is not null)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(seen == "size-window", $"a 15-byte object was not stamped after {tries} writes: {Py.Repr(seen)}");

        var sizes = new Dictionary<string, int>(StringComparer.Ordinal) { ["at-low"] = Low, ["above-low"] = Low + 1, ["below-high"] = High - 1, ["at-high"] = High };
        foreach (var (key, size) in sizes)
        {
            await Put(s3, bucket, key, size);
        }

        var got = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var key in sizes.Keys)
        {
            got[key] = await RuleOf(s3, bucket, key);
        }

        var want = new Dictionary<string, object?>(StringComparer.Ordinal) { ["at-low"] = null, ["above-low"] = "size-window", ["below-high"] = "size-window", ["at-high"] = null };
        Ensure(Py.Equal(got, want), $"by size {Py.Repr(sizes)}, x-amz-expiration rule ids were {Py.Repr(got)}; expected {Py.Repr(want)} (both bounds exclusive)");
    }

    /// <summary><c>_bound</c>: seconds a wait may take, leaving the teardown a minute of the check's time.</summary>
    private static double Bound(FidelityContext ctx, double floor) => Math.Max(floor, ctx.TimeLeftSeconds - 60.0);

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, int size) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(S3Fidelity.Repeat('m', size)) });

    /// <summary><c>_rule_of</c>: the rule id x-amz-expiration names for an object, or null when no rule applies.</summary>
    private static async Task<string?> RuleOf(AmazonS3Client s3, string bucket, string key)
    {
        var raw = await S3Fidelity.HeadExpiration(s3, bucket, key);
        if (raw is null)
        {
            return null;
        }

        var match = System.Text.RegularExpressions.Regex.Match(raw, "rule-id=\"([^\"]+)\"$");
        Ensure(match.Success, $"x-amz-expiration on {Py.Repr(key)} names no rule-id: {Py.Repr(raw)}");
        return match.Groups[1].Value;
    }
}
