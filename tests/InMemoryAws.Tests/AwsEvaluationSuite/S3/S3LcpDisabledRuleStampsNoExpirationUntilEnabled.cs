// Translated from behavioral/s3/check_s3_lcp_disabled_rule_stamps_no_expiration_until_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-disabled-rule-stamps-no-expiration-until-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpDisabledRuleStampsNoExpirationUntilEnabled
{
    /// <summary>
    /// A Disabled rule stamps nothing on the objects it matches; enabling it makes it stamp them. The
    /// configuration reads the same with the rule disabled, so only the object side shows whether
    /// Status is honoured; the enabled sibling is the positive control that evaluation is live at all.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-disabled-rule-stamps-no-expiration-until-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(s3, bucket, Rules("Disabled"));
        await S3LcpFidelity.SettledLifecycle(s3, bucket, r => Statuses(r).SequenceEqual(["Disabled", "Enabled"]), $"the off/on configuration on {bucket}");

        // Barrier and positive control in one: the enabled rule's stamp proves the evaluator holds THIS
        // configuration before the disabled rule's absence is read.
        var on = await S3LcpFidelity.AwaitStamp(s3, bucket, "on/a");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "off/a", ContentBody = "x" });
        Ensure(
            S3Fidelity.ExpirationStamp(on.Expiration) == (S3Fidelity.MidnightAfter(on.LastModified, 4), "on"),
            $"positive control: on/a carries {Py.Repr(on.Expiration)}; the enabled 4-day rule matches it");
        var off = await S3Fidelity.HeadExpiration(s3, bucket, "off/a");
        Ensure(off is null, $"off/a carries x-amz-expiration {Py.Repr(off)} while its only matching rule is Disabled");

        await S3Fidelity.PutLifecycle(s3, bucket, Rules("Enabled"));
        await S3LcpFidelity.SettledLifecycle(s3, bucket, r => Statuses(r).SequenceEqual(["Enabled", "Enabled"]), $"the re-enabled configuration on {bucket}");

        // The object-side evaluator converges LATER than the GET view, so the stamp is awaited on fresh
        // keys and the first stamped one is graded exactly.
        var now = await S3LcpFidelity.AwaitStamp(s3, bucket, "off/b");
        Ensure(
            S3Fidelity.ExpirationStamp(now.Expiration) == (S3Fidelity.MidnightAfter(now.LastModified, 1), "off"),
            $"once enabled, an off/ object carries {Py.Repr(now.Expiration)}; the 1-day rule matches it");
    }

    private static LifecycleRule[] Rules(string offStatus) =>
        [S3LcpFidelity.Expiring("off", "off/", 1, offStatus), S3LcpFidelity.Expiring("on", "on/", 4)];

    private static List<object?> Statuses(object? read) =>
        S3LcpFidelity.IsConfig(read) ? [.. S3LcpFidelity.Rules(read).Select(r => r["Status"])] : [];
}
