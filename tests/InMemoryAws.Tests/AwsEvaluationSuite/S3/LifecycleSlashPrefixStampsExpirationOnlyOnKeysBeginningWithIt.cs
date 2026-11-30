// Translated from behavioral/s3/check_lifecycle_slash_prefix_stamps_expiration_only_on_keys_beginning_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-slash-prefix-stamps-expiration-only-on-keys-beginning-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleSlashPrefixStampsExpirationOnlyOnKeysBeginningWithIt
{
    private const string Check = "lifecycle-slash-prefix-stamps-expiration-only-on-keys-beginning-with-it";
    private const string Prefix = "archive/";
    private const string RuleId = "expire-archive-folder";
    private const int Days = 3;
    private static readonly string[] Inside = ["archive/a.txt", "archive/nested/deep/b.bin", "archive/"];

    // Near misses: shorter than the prefix, different case, the prefix not at the start, a sibling.
    private static readonly string[] Outside = ["archive", "Archive/c.txt", "old/archive/d.txt", "archive-2/e.txt"];

    /// <summary>
    /// A lifecycle rule filtered by a slash-terminated prefix stamps x-amz-expiration on every key that
    /// begins with it and on no key that does not: case, position and a shorter key all miss.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-slash-prefix-stamps-expiration-only-on-keys-beginning-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcpfx-");

        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring(RuleId, Prefix, Days));
        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        List<(object?, object?)> summary = [.. rules.Select(r => (r["ID"], ((Dictionary<string, object?>)r["Filter"]!).GetValueOrDefault("Prefix")))];
        Ensure(summary.SequenceEqual([(RuleId, Prefix)]), $"GetBucketLifecycleConfiguration returned {Py.Repr(rules)}");

        var budget = WaitBudget(ctx, 120.0);
        foreach (var key in Inside)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"inside {key}" });
            var head = await Stamped(s3, bucket, key, budget);
            var got = Parse(head.Expiration);
            var want = (ExpectedDate(head.LastModified, Days), RuleId);
            Ensure(got == want, $"HeadObject on {Py.Repr(key)} reports expiration {Py.Repr(got)}, expected {Py.Repr(want)}");
        }

        foreach (var key in Outside)
        {
            var (_, putHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"outside {key}" }));
            var put = putHeaders.GetValueOrDefault("x-amz-expiration");
            Ensure(put is null, $"PutObject of {Py.Repr(key)}, which does not begin with {Py.Repr(Prefix)}, carried expiration {Py.Repr(put)}");
            var head = await S3Fidelity.HeadExpiration(s3, bucket, key);
            Ensure(head is null, $"HeadObject on {Py.Repr(key)}, which does not begin with {Py.Repr(Prefix)}, carried expiration {Py.Repr(head)}");
        }

        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual(Inside.Concat(Outside).Order(StringComparer.Ordinal)), $"bucket lists {Py.Repr(listed)}");
    }

    private static double WaitBudget(FidelityContext ctx, double cap) => Math.Max(5.0, Math.Min(cap, ctx.TimeLeftSeconds - 30.0));

    /// <summary><c>_parse(header)</c>: the header's raw (expiry-date, rule-id), or null.</summary>
    private static (string, string)? Parse(string? header)
    {
        if (header is null)
        {
            return null;
        }

        var m = S3Fidelity.ExpirationHeaderForm.Match(header);
        Ensure(m.Success, $"x-amz-expiration {Py.Repr(header)} is not expiry-date=\"...\", rule-id=\"...\"");
        return (m.Groups["date"].Value, m.Groups["rule"].Value);
    }

    /// <summary><c>_expected_date</c>: creation time plus Days, rounded up to the next midnight UTC.</summary>
    private static string ExpectedDate(DateTime lastModified, int days) =>
        S3Fidelity.NextMidnightAfter(lastModified, days).ToString("ddd, dd MMM yyyy 00:00:00 'GMT'", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<(DateTime LastModified, string? Expiration)> Stamped(AmazonS3Client s3, string bucket, string key, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            if (head.Expiration is not null || clock.Elapsed.TotalSeconds > budgetS)
            {
                return (head.LastModified, head.Expiration);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
