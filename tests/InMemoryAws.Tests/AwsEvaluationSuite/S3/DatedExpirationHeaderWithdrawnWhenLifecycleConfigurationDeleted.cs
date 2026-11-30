// Translated from behavioral/s3/check_dated_expiration_header_withdrawn_when_lifecycle_configuration_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.dated-expiration-header-withdrawn-when-lifecycle-configuration-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class DatedExpirationHeaderWithdrawnWhenLifecycleConfigurationDeleted
{
    private const string Check = "dated-expiration-header-withdrawn-when-lifecycle-configuration-deleted";
    private const string RuleId = "close-quarter-drafts";
    private const string Matched = "drafts/q3-forecast.csv";
    private const string Unmatched = "final/q3-forecast.csv";
    private const string Late = "drafts/q4-forecast.csv";

    /// <summary>
    /// A date-based expiration shows on each matching object's Expiration header, old and new, and
    /// deleting the lifecycle configuration withdraws it from every object while the data stays.
    /// </summary>
    [Test]
    [DisplayName("s3.dated-expiration-header-withdrawn-when-lifecycle-configuration-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-dexp-");

        foreach (var key in new[] { Matched, Unmatched })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"rows for {key}" });
        }

        var today = FidelityTime.UtcNow.UtcDateTime.Date;
        var expiry = DateTime.SpecifyKind(today.AddDays(45), DateTimeKind.Utc);
        var expected = $"expiry-date=\"{expiry.ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", System.Globalization.CultureInfo.InvariantCulture)}\", rule-id=\"{RuleId}\"";

        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "drafts/" },
            Expiration = new LifecycleRuleExpiration { Date = expiry },
        });
        await WaitHeader(ctx, s3, bucket, Matched, expected);
        var other = await S3Fidelity.HeadExpiration(s3, bucket, Unmatched);
        Ensure(other is null, $"an object outside the rule's prefix carried Expiration {Py.Repr(other)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Late, ContentBody = $"rows for {Late}" });
        await WaitHeader(ctx, s3, bucket, Late, expected);

        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
        var gone = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(gone == S3Fidelity.NoLifecycle, $"reading the deleted lifecycle configuration answered {S3Fidelity.Repr(gone)}");
        await WaitHeader(ctx, s3, bucket, Matched, null);
        await WaitHeader(ctx, s3, bucket, Late, null);
        var body = await S3Fidelity.GetBytes(s3, bucket, Matched);
        Ensure(body.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes($"rows for {Matched}")), $"the object read back {Py.Repr(body)}");
    }

    /// <summary>
    /// <c>_wait_header</c>: polls HeadObject until its Expiration header equals <paramref name="want"/>
    /// (null for absent), for most of the time left.
    /// </summary>
    private static async Task WaitHeader(FidelityContext ctx, AmazonS3Client s3, string bucket, string key, string? want)
    {
        var left = ctx.TimeLeftSeconds;
        var deadline = Math.Max(15.0, Math.Min(240.0, left - 45.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await S3Fidelity.HeadExpiration(s3, bucket, key);
            if (seen == want)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"Expiration header on {Py.Repr(key)} stayed {Py.Repr(seen)}, expected {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
