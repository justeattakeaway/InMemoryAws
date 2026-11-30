// Translated from behavioral/s3/check_lifecycle_and_prefix_with_size_range_stamps_only_objects_meeting_all_three.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-and-prefix-with-size-range-stamps-only-objects-meeting-all-three</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleAndPrefixWithSizeRangeStampsOnlyObjectsMeetingAllThree
{
    private const string Check = "lifecycle-and-prefix-with-size-range-stamps-only-objects-meeting-all-three";
    private const string RuleId = "sized-logs";
    private const string Prefix = "logs/";
    private const int Above = 64;
    private const int Below = 512;
    private const int Days = 3;

    /// <summary>
    /// A lifecycle rule whose And filter joins a prefix with a size range stamps x-amz-expiration
    /// only on objects under the prefix whose size lies strictly inside the range.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-and-prefix-with-size-range-stamps-only-objects-meeting-all-three")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lfa-");

        var rule = new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = Prefix, ObjectSizeGreaterThan = Above, ObjectSizeLessThan = Below } },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        };
        await S3Fidelity.PutLifecycle(s3, bucket, rule);
        var stored = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        var filters = stored.Select(r => r.GetValueOrDefault("Filter")).ToList();
        var want = new List<object?> { S3Fidelity.Boto(rule)["Filter"] };
        Ensure(Py.Equal(filters, want), $"GetBucketLifecycleConfiguration returned filters {Py.Repr(filters)}, expected {Py.Repr(want)}");

        var inside = S3Fidelity.Repeat('m', 200);
        var (key, head) = await FirstStamped(ctx, s3, bucket, inside);
        var (when, ruleId) = S3Fidelity.ExpirationStamp(head.Expiration)!.Value;
        Ensure(ruleId == RuleId, $"{Py.Repr(key)} names rule {Py.Repr(ruleId)}, expected {Py.Repr(RuleId)}");
        var expected = S3Fidelity.MidnightAfter(head.LastModified, Days);
        Ensure(
            when == expected,
            $"{Py.Repr(key)} expires {when:O}, expected {expected:O} (write time + {Days} days, up to the next midnight UTC)");

        // Each of these misses exactly one of the three conditions; one more matches all of them.
        var cases = new (string Name, byte[] Payload, bool Hit)[]
        {
            ($"{Prefix}too-small", S3Fidelity.Repeat('s', 10), false),
            ($"{Prefix}at-lower-bound", S3Fidelity.Repeat('l', Above), false),
            ($"{Prefix}just-above-lower", S3Fidelity.Repeat('a', Above + 1), true),
            ($"{Prefix}at-upper-bound", S3Fidelity.Repeat('u', Below), false),
            ($"{Prefix}too-large", S3Fidelity.Repeat('b', 2048), false),
            ("data/right-size", inside, false),
            ("xlogs/right-size", inside, false),
        };
        var seen = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, payload, _) in cases)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = name, InputStream = new MemoryStream(payload) });
            var stamp = S3Fidelity.ExpirationStamp(await S3Fidelity.HeadExpiration(s3, bucket, name));
            seen[name] = stamp?.Rule;
        }

        var wanted = cases.ToDictionary(c => c.Name, c => (object?)(c.Hit ? RuleId : null), StringComparer.Ordinal);
        Ensure(
            Py.Equal(seen, wanted),
            $"rule ids stamped per key were {Py.Repr(seen)}; expected {Py.Repr(wanted)} for prefix {Py.Repr(Prefix)} and sizes strictly between {Above} and {Below} bytes");

        // GetObject reports the same rule as HeadObject for the matching key.
        var (got, gotHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectAsync(bucket, key));
        using (got)
        {
            await S3Fidelity.ReadBody(got);
        }

        var viaGet = gotHeaders.GetValueOrDefault("x-amz-expiration");
        Ensure(
            S3Fidelity.ExpirationStamp(viaGet) == (when, ruleId),
            $"GetObject Expiration {Py.Repr(viaGet)} differs from HeadObject's {Py.Repr(head.Expiration)}");
    }

    /// <summary>
    /// <c>_first_stamped</c>: writes fresh matching keys until one carries an Expiration header; a new
    /// configuration reaches the per-object evaluator some time after it reads back.
    /// </summary>
    private static async Task<(string Key, (DateTime LastModified, string? Expiration) Head)> FirstStamped(FidelityContext ctx, AmazonS3Client s3, string bucket, byte[] body)
    {
        var limit = Math.Max(5.0, Math.Min(420.0, ctx.TimeLeftSeconds - 30.0));
        var start = FidelityTime.StartNew();
        var round = 0;
        while (true)
        {
            round++;
            var key = $"{Prefix}inside-{round.ToString("000", CultureInfo.InvariantCulture)}";
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
            var (lastModified, expiration, _) = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            if (expiration is not null)
            {
                return (key, (lastModified, expiration));
            }

            if (start.Elapsed.TotalSeconds > limit || round >= 25)
            {
                throw Fail(
                    $"no object matching prefix and size range was stamped after {round} writes over {start.Elapsed.TotalSeconds:F0}s; last HeadObject Expiration {Py.Repr(expiration)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0 * Math.Min(round, 8)));
        }
    }
}
