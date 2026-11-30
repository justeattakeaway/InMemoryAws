// Translated from behavioral/s3/check_lifecycle_size_filter_bounds_exclude_objects_of_exactly_either_size.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-size-filter-bounds-exclude-objects-of-exactly-either-size</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleSizeFilterBoundsExcludeObjectsOfExactlyEitherSize
{
    private const string Check = "lifecycle-size-filter-bounds-exclude-objects-of-exactly-either-size";
    private const int Low = 64;
    private const int High = 128;
    private const int Days = 3;
    private const string RuleId = "mid-sized-only";

    /// <summary>
    /// ObjectSizeGreaterThan and ObjectSizeLessThan are exclusive: an object of exactly either size
    /// gets no x-amz-expiration, while one byte inside each bound is stamped with the rule's expiry.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-size-filter-bounds-exclude-objects-of-exactly-either-size")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcsize-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Expiration = new LifecycleRuleExpiration { Days = Days },
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = string.Empty, ObjectSizeGreaterThan = Low, ObjectSizeLessThan = High } },
        });
        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        Ensure(stored.Select(r => r["ID"]).SequenceEqual([RuleId]), $"the stored rules are {Py.Repr(stored)}");

        // The stamp is decided when an object is written: rewrite an in-range probe until the rule
        // is in force, so the boundary objects below are judged by it.
        await WriteUntilStamped(ctx, s3, bucket, "probe.bin", Low + 10);

        var sizes = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["at-low.bin"] = Low,
            ["above-low.bin"] = Low + 1,
            ["below-high.bin"] = High - 1,
            ["at-high.bin"] = High,
        };
        foreach (var (key, size) in sizes)
        {
            await Put(s3, bucket, key, 'z', size);
        }

        foreach (var key in new[] { "above-low.bin", "below-high.bin" })
        {
            var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            Ensure(head.ContentLength == sizes[key], $"{key} holds {head.ContentLength} bytes");
            var parsed = S3Fidelity.ExpirationHeaderForm.Match(head.Expiration ?? string.Empty);
            Ensure(parsed.Success, $"{key} ({sizes[key]} bytes) lies inside the bounds but carried {Py.Repr(head.Expiration)}");
            Ensure(parsed.Groups["rule"].Value == RuleId, $"{key} names rule {Py.Repr(parsed.Groups["rule"].Value)}");
            var got = S3Fidelity.ExpirationStamp(head.Expiration)!.Value.When;
            var want = S3Fidelity.MidnightAfter(head.LastModified, Days);
            Ensure(got == want, $"{key} expires {got:O}, expected {want:O}");
        }

        foreach (var key in new[] { "at-low.bin", "at-high.bin" })
        {
            var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            Ensure(head.ContentLength == sizes[key], $"{key} holds {head.ContentLength} bytes");
            Ensure(
                head.Expiration is null,
                $"{key} is exactly {sizes[key]} bytes, a bound the filter excludes, yet carried {Py.Repr(head.Expiration)}");
        }
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, char fill, int size) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(S3Fidelity.Repeat(fill, size)) });

    /// <summary><c>_write_until_stamped</c>: rewrites the key with backoff until HeadObject shows an x-amz-expiration stamp.</summary>
    private static async Task WriteUntilStamped(FidelityContext ctx, AmazonS3Client s3, string bucket, string key, int size)
    {
        var budget = Math.Max(30.0, Math.Min(480.0, ctx.TimeLeftSeconds / 2));
        var clock = FidelityTime.StartNew();
        var pause = 2.0;
        string? last = null;
        for (var i = 0; i < 25; i++)
        {
            await Put(s3, bucket, key, 'p', size);
            last = (await S3Fidelity.HeadWithExpiration(s3, bucket, key)).Expiration;
            if (!string.IsNullOrEmpty(last))
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds + pause > budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 20.0);
        }

        throw Fail($"a {size}-byte object inside the size bounds was never stamped within {budget:F0}s; last HeadObject Expiration {Py.Repr(last)}");
    }
}
