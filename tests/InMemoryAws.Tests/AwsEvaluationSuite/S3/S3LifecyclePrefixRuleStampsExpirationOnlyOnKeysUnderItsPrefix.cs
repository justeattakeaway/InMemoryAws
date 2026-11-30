// Translated from behavioral/s3/check_s3_lifecycle_prefix_rule_stamps_expiration_only_on_keys_under_its_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-prefix-rule-stamps-expiration-only-on-keys-under-its-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecyclePrefixRuleStampsExpirationOnlyOnKeysUnderItsPrefix
{
    private const string Check = "s3-lifecycle-prefix-rule-stamps-expiration-only-on-keys-under-its-prefix";
    private const int Days = 3;

    /// <summary>How long the object-side evaluator may take to apply a new configuration.</summary>
    private const double StampWaitS = 420;

    private const string RuleId = "expire-quarterly-reports";
    private const string Inside = "reports/2024/q1.csv";

    /// <summary>Keys that share text with the prefix but do not start with it, byte for byte.</summary>
    private static readonly string[] Outside = ["reports", "Reports/q1.csv", "archive/reports/q1.csv", "report/q1.csv"];

    private static readonly Regex ExpiryForm = new("^expiry-date=\"(?<date>[^\"]+)\", rule-id=\"(?<rule>[^\"]*)\"$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A lifecycle expiration rule filtered by key prefix stamps x-amz-expiration, naming the rule and
    /// its computed date, only on objects whose keys start with that prefix, compared case-sensitively.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-prefix-rule-stamps-expiration-only-on-keys-under-its-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcprefix-");

        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "reports/" },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });

        // The object-side evaluator can lag the configuration read by minutes.
        await AwaitStamp(s3, bucket, "reports/", Math.Max(30.0, Math.Min(StampWaitS, ctx.TimeLeftSeconds / 2)));
        var stored = await StoredRules(s3, bucket, Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4)));
        var pairs = stored.Select(r => (r["ID"], r["Filter"])).ToList();
        Ensure(
            Py.Equal(pairs, new List<(object?, object?)> { (RuleId, new Dictionary<string, object?> { ["Prefix"] = "reports/" }) }),
            $"GetBucketLifecycleConfiguration returned {Py.Repr(stored)}, expected the one 'reports/' rule");

        var put = await PutExpiration(s3, bucket, Inside, "q1\n");
        Ensure(put is not null, $"PutObject of {Py.Repr(Inside)} under the prefix answered no x-amz-expiration");
        var (lastModified, headExpiration, _) = await S3Fidelity.HeadWithExpiration(s3, bucket, Inside);
        Ensure(headExpiration == put, $"HeadObject {Py.Repr(Inside)} answers {Py.Repr(headExpiration)}, PutObject {Py.Repr(put)}");
        var (when, rule) = Parse(headExpiration!);
        Ensure(rule == RuleId, $"{Py.Repr(Inside)} names rule {Py.Repr(rule)}, expected {Py.Repr(RuleId)}");
        var expected = S3Fidelity.NextMidnightAfter(lastModified, Days);
        Ensure(when == expected, $"{Py.Repr(Inside)} last modified {S3Fidelity.IsoSeconds(lastModified)} expires {S3Fidelity.IsoSeconds(when)}, expected {S3Fidelity.IsoSeconds(expected)}");

        foreach (var key in Outside)
        {
            var outExpiration = await PutExpiration(s3, bucket, key, $"row for {key}\n");
            Ensure(
                outExpiration is null,
                $"{Py.Repr(key)} does not start with 'reports/' but PutObject answered x-amz-expiration "
                + Py.Repr(outExpiration));
            var other = await S3Fidelity.HeadExpiration(s3, bucket, key);
            Ensure(
                other is null,
                $"{Py.Repr(key)} does not start with 'reports/' but HeadObject answers Expiration "
                + Py.Repr(other));
        }
    }

    /// <summary>PutObject's raw <c>x-amz-expiration</c>, or null.</summary>
    private static async Task<string?> PutExpiration(AmazonS3Client s3, string bucket, string key, string body)
    {
        var (_, headers) = await S3Fidelity.WithHeaders(s3, () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body }));
        return headers.GetValueOrDefault("x-amz-expiration");
    }

    private static (DateTime When, string Rule) Parse(string header)
    {
        var m = ExpiryForm.Match(header);
        Ensure(m.Success, $"x-amz-expiration {Py.Repr(header)} is not expiry-date=\"...\", rule-id=\"...\"");
        var when = DateTime.ParseExact(m.Groups["date"].Value, "ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        return (DateTime.SpecifyKind(when, DateTimeKind.Utc), Uri.UnescapeDataString(m.Groups["rule"].Value));
    }

    /// <summary><c>_await_stamp</c>: writes fresh keys under <paramref name="prefix"/> until one is stamped.</summary>
    private static async Task AwaitStamp(AmazonS3Client s3, string bucket, string prefix, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        var pause = 2.0;
        var n = 0;
        while (true)
        {
            n++;
            var key = $"{prefix}barrier-{n:D2}.csv";
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "barrier\n" });
            var head = await S3Fidelity.HeadExpiration(s3, bucket, key);
            if (head is not null)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds + pause > budgetS)
            {
                throw Fail(
                    $"no object written under {Py.Repr(prefix)} was stamped within {budgetS.ToString("0", CultureInfo.InvariantCulture)}s "
                    + $"({n} writes); last HeadObject Expiration {Py.Repr(head)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 30.0);
        }
    }

    /// <summary><c>_stored_rules</c>: the rules once the configuration is readable.</summary>
    private static async Task<List<Dictionary<string, object?>>> StoredRules(IAmazonS3 s3, string bucket, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
            if (rules is not null)
            {
                return rules;
            }

            if (code != "NoSuchLifecycleConfiguration" || clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"GetBucketLifecycleConfiguration raised {code}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
