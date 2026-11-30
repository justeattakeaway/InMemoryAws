// Translated from behavioral/s3/check_s3_lifecycle_empty_prefix_filter_stamps_every_key_until_a_prefix_narrows_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-empty-prefix-filter-stamps-every-key-until-a-prefix-narrows-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleEmptyPrefixFilterStampsEveryKeyUntilAPrefixNarrowsIt
{
    /// <summary>Lifecycle changes reach the object read path eventually; each read polls to its condition.</summary>
    private const double PropagationDeadlineS = 600.0;

    private static readonly string[] Keys = ["top.txt", "logs/app.log", "logsx.txt", "deep/a/b/c.bin"];
    private static readonly Regex HeaderForm = new("^expiry-date=\"(?<date>[^\"]+)\", rule-id=\"(?<rule>[^\"]+)\"$", RegexOptions.CultureInvariant);

    /// <summary>
    /// An expiration rule whose Filter has an empty Prefix applies to every key in the bucket;
    /// replacing it with a prefixed Filter leaves only keys under that prefix with an expiry.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-empty-prefix-filter-stamps-every-key-until-a-prefix-narrows-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcscope-");

        var modified = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var key in Keys)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"payload of {key}" });
            modified[key] = S3Fidelity.Utc((await s3.GetObjectMetadataAsync(bucket, key)).LastModified);
        }

        var whole = Rule("whole-bucket", string.Empty, 3);
        await S3Fidelity.PutLifecycle(s3, bucket, whole);
        var stored = await Until(ctx, () => RuleIds(s3, bucket), r => r.ContainsKey("whole-bucket"), "the empty-prefix rule reads back");
        var wantFilter = S3Fidelity.Boto(whole.Filter);
        Ensure(
            Py.Equal(stored["whole-bucket"]["Filter"], wantFilter),
            $"the stored Filter should be the empty Prefix sent; read {Py.Repr(stored["whole-bucket"]["Filter"])}");

        foreach (var key in Keys)
        {
            (string, string)? want = (Due(modified[key], 3), "whole-bucket");
            var got = await Until(ctx, () => Stamp(s3, bucket, key), s => s == want, $"{Py.Repr(key)} carries the empty-prefix rule's expiry {Repr(want)}");
            Ensure(got == want, $"{Py.Repr(key)}: expected {Repr(want)}, got {Repr(got)}");
        }

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("logs-only", "logs/", 5));
        await Until(ctx, () => RuleIds(s3, bucket), r => r.Keys.SequenceEqual(["logs-only"]), "the prefixed rule replaces the empty-prefix one");

        (string, string)? inside = (Due(modified["logs/app.log"], 5), "logs-only");
        var gotInside = await Until(ctx, () => Stamp(s3, bucket, "logs/app.log"), s => s == inside, $"logs/app.log carries the prefixed rule's expiry {Repr(inside)}");
        Ensure(gotInside == inside, $"logs/app.log: expected {Repr(inside)}, got {Repr(gotInside)}");
        foreach (var key in new[] { "top.txt", "logsx.txt", "deep/a/b/c.bin" })
        {
            var got = await Until(ctx, () => Stamp(s3, bucket, key), s => s is null, $"{Py.Repr(key)}, outside the logs/ prefix, loses its expiry");
            Ensure(got is null, $"{Py.Repr(key)} is outside logs/ but still reports {Repr(got)}");
        }

        // The narrowed rule still stamps the matching key after the others cleared.
        var final = await Stamp(s3, bucket, "logs/app.log");
        Ensure(final == inside, $"logs/app.log should keep {Repr(inside)}; it now reports {Repr(final)}");
    }

    private static LifecycleRule Rule(string id, string prefix, int days) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = prefix },
        Expiration = new LifecycleRuleExpiration { Days = days },
    };

    /// <summary><c>_until</c>: re-runs <paramref name="read"/> every 2 s until <paramref name="done"/> holds.</summary>
    private static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        var budget = Math.Max(30.0, Math.Min(PropagationDeadlineS, ctx.TimeLeftSeconds - 90.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var got = await read();
            if (done(got))
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{what}: never held; last read {Py.Repr(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_stamp</c>: (expiry date, rule id) from HeadObject's Expiration header, or null when absent.</summary>
    private static async Task<(string, string)?> Stamp(AmazonS3Client s3, string bucket, string key)
    {
        var raw = await S3Fidelity.HeadExpiration(s3, bucket, key);
        if (raw is null)
        {
            return null;
        }

        var m = HeaderForm.Match(raw);
        Ensure(m.Success, $"Expiration header on {Py.Repr(key)} has an unexpected form: {Py.Repr(raw)}");
        return (m.Groups["date"].Value, m.Groups["rule"].Value);
    }

    /// <summary><c>_due</c>: creation time plus <paramref name="days"/>, rounded up to the next UTC midnight.</summary>
    private static string Due(DateTime modified, int days) =>
        S3Fidelity.NextMidnightAfter(modified, days).ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture);

    /// <summary><c>_rule_ids</c>: the stored rules by ID; empty for NoSuchLifecycleConfiguration.</summary>
    private static async Task<Dictionary<string, Dictionary<string, object?>>> RuleIds(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
        if (rules is null)
        {
            return code == "NoSuchLifecycleConfiguration" ? [] : throw Fail($"GetBucketLifecycleConfiguration raised {code}");
        }

        return rules.ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
    }

    private static string Repr((string, string)? stamp) =>
        stamp is { } s ? $"({Py.Repr(s.Item1)}, {Py.Repr(s.Item2)})" : "None";
}
