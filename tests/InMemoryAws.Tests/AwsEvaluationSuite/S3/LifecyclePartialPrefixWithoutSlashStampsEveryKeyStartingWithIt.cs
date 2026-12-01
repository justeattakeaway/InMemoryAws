// Translated from behavioral/s3/check_lifecycle_partial_prefix_without_slash_stamps_every_key_starting_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-partial-prefix-without-slash-stamps-every-key-starting-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecyclePartialPrefixWithoutSlashStampsEveryKeyStartingWithIt
{
    private const string Check = "lifecycle-partial-prefix-without-slash-stamps-every-key-starting-with-it";
    private const string Partial = "sales";
    private const string RuleId = "sales-years";
    private const int Days = 5;

    // Keys under several "folders" that share the partial prefix, and keys that merely resemble it.
    private static readonly string[] Match = ["sales1999/q1.csv", "sales2000/q2.csv", "sales2001/q3.csv", "salesforce.json", "sales"];
    private static readonly string[] Miss = ["Sales2002/q4.csv", "presales/q1.csv", "sale/q2.csv", "2001/sales.csv"];

    /// <summary>
    /// A lifecycle prefix with no trailing slash matches every key starting with that string, across
    /// folders and plain names alike, while a key that differs in case or contains it later is not.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-partial-prefix-without-slash-stamps-every-key-starting-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcpart-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Filter = new LifecycleFilter { Prefix = Partial },
            Status = LifecycleRuleStatus.Enabled,
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });

        var waitS = Math.Max(5.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        var stamped = new Dictionary<string, (string Date, string Rule)?>(StringComparer.Ordinal);
        foreach (var key in Match)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "quarterly figures" });
            var (lastModified, expiration) = await ExpirationOf(s3, bucket, key, waitS);
            stamped[key] = expiration;
            var want = (Due(lastModified), RuleId);
            Ensure(expiration == want, $"{Py.Repr(key)} starts with {Py.Repr(Partial)} but HeadObject reports expiration {Repr(expiration)}");
        }

        foreach (var key in Miss)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "unrelated figures" });
            var (_, expiration) = await ExpirationOf(s3, bucket, key, 0.0);
            Ensure(expiration is null, $"{Py.Repr(key)} does not start with {Py.Repr(Partial)} but HeadObject reports expiration {Repr(expiration)}");
        }

        var (got, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectAsync(bucket, "salesforce.json"));
        using (got)
        {
            Ensure((await S3Fidelity.ReadBody(got)).AsSpan().SequenceEqual("quarterly figures"u8), "GetObject returned a different body");
        }

        var viaGet = Parse(headers.GetValueOrDefault("x-amz-expiration") ?? string.Empty);
        Ensure(viaGet == stamped["salesforce.json"], $"GetObject reports expiration {Repr(viaGet)}, HeadObject {Repr(stamped["salesforce.json"])}");
    }

    /// <summary><c>_due</c>: creation day plus Days, at the following midnight UTC, in the header's date form.</summary>
    private static string Due(DateTime lastModified) =>
        S3Fidelity.NextMidnightAfter(lastModified, Days).ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture);

    private static (string Date, string Rule)? Parse(string raw)
    {
        var match = S3Fidelity.ExpirationHeaderForm.Match(raw);
        return match.Success ? (match.Groups["date"].Value, match.Groups["rule"].Value) : null;
    }

    /// <summary><c>_expiration_of</c>: HeadObject's parsed expiration, polled until present or <paramref name="untilS"/> elapses.</summary>
    private static async Task<(DateTime LastModified, (string Date, string Rule)? Expiration)> ExpirationOf(AmazonS3Client s3, string bucket, string key, double untilS)
    {
        var clock = FidelityTime.StartNew();
        var head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
        while (head.Expiration is null && clock.Elapsed.TotalSeconds < untilS)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
        }

        if (head.Expiration is null)
        {
            return (head.LastModified, null);
        }

        var parsed = Parse(head.Expiration);
        Ensure(parsed is not null, $"x-amz-expiration on {Py.Repr(key)} has an unexpected form: {Py.Repr(head.Expiration)}");
        return (head.LastModified, parsed);
    }

    private static string Repr((string Date, string Rule)? expiration) =>
        expiration is { } e ? $"({Py.Repr(e.Date)}, {Py.Repr(e.Rule)})" : "None";
}
