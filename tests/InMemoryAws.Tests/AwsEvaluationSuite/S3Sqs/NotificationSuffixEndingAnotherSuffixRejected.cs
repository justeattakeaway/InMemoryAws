// Translated from behavioral/s3__sqs/check_notification_suffix_ending_another_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3Sqs;

/// <summary>s3__sqs.notification-suffix-ending-another-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSuffixEndingAnotherSuffixRejected
{
    private const string Check = "notification-suffix-ending-another-suffix-rejected";
    private const string ExpectedMessage =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// Under one prefix and event type, suffixes jpg and pg overlap (a key can end with both) and are
    /// refused; the disjoint suffixes .jpg and .png are accepted and each routes its own keys.
    /// </summary>
    [Test]
    [DisplayName("s3__sqs.notification-suffix-ending-another-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = FidelityContext.UniqueName("sim2real-suffixes-");
        var (url, arn) = await S3NotificationRuleChecks.OwnedQueue(ctx, "sim2real-suffixes-q-", bucket, Check);
        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        var jpg = ImageRule("jpg", arn, "jpg");
        await S3NotificationRuleChecks.PutFirst(ctx, s3, bucket, [jpg]);

        var pg = ImageRule("pg", arn, "pg");
        var err = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [jpg, pg]),
            "the configuration was expected to be refused but was accepted");
        Ensure(
            err == ("InvalidArgument", ExpectedMessage),
            $"suffixes jpg and pg under images/ answered {S3Fidelity.Repr(err)}, expected InvalidArgument with {Py.Repr(ExpectedMessage)}");
        var stored = await Suffixes(s3, bucket);
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?> { ["jpg"] = new[] { "jpg" } }),
            $"the refused put left the stored suffixes as {Py.Repr(stored)}");

        var dotJpg = ImageRule("jpg", arn, ".jpg");
        var dotPng = ImageRule("png", arn, ".png");
        await S3Fidelity.PutQueueRules(s3, bucket, [dotJpg, dotPng]);
        stored = await Suffixes(s3, bucket);
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?> { ["jpg"] = new[] { ".jpg" }, ["png"] = new[] { ".png" } }),
            $"the disjoint-suffix pair was stored as {Py.Repr(stored)}");

        const string jpgKey = "images/cat.jpg";
        const string pngKey = "images/cat.png";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = jpgKey, InputStream = new MemoryStream([0xFF, 0xD8, 0xFF]) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = pngKey, InputStream = new MemoryStream([0x89, 0x50, 0x4E, 0x47]) });
        string[] keys = [jpgKey, pngKey];
        var seen = await S3NotificationRuleChecks.RecordsUntil(
            ctx, sqs, url,
            s => keys.All(k => s.Exists(r => r.Key == k)),
            s => $"keys {Py.Repr(keys.Where(k => !s.Exists(r => r.Key == k)).Order(StringComparer.Ordinal).ToList())} produced no event; got {S3NotificationRuleChecks.Repr(S3NotificationRuleChecks.ByKey(s))}");
        var routed = S3NotificationRuleChecks.ByKey(seen);
        Ensure(
            S3NotificationRuleChecks.SameRoutes(routed, new() { [jpgKey] = ["jpg"], [pngKey] = ["png"] }),
            $"Put events were routed as {S3NotificationRuleChecks.Repr(routed)}");
    }

    /// <summary><c>_image_rule</c>: a rule for object creation under images/ ending in <paramref name="suffix"/>.</summary>
    private static QueueConfiguration ImageRule(string id, string arn, string suffix) =>
        S3NotificationRuleChecks.Rule(id, arn, ["s3:ObjectCreated:Put"], ("prefix", "images/"), ("suffix", suffix));

    /// <summary><c>_suffixes</c>: id to stored suffix of each queue rule.</summary>
    private static async Task<Dictionary<string, object?>> Suffixes(IAmazonS3 s3, string bucket) =>
        (await S3Fidelity.StoredQueueRules(s3, bucket)).ToDictionary(
            r => r.Id,
            r => (object?)S3NotificationRuleChecks.Filters(r).Where(f => f.Name == "Suffix").Select(f => f.Value).ToArray());
}
