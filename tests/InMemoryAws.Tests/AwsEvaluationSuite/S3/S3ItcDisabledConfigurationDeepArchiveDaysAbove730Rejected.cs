// Translated from behavioral/s3/check_s3_itc_disabled_configuration_deep_archive_days_above_730_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-disabled-configuration-deep-archive-days-above-730-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcDisabledConfigurationDeepArchiveDaysAbove730Rejected
{
    /// <summary>
    /// A Disabled configuration is still validated: DEEP_ARCHIVE_ACCESS at 731 days is InvalidAccessTier.
    /// The 730-day ceiling is accepted and listed as Disabled, and the refused re-put under the same Id
    /// leaves that stored document unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-disabled-configuration-deep-archive-days-above-730-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-dis-");
        var stored = S3Fidelity.Tiering("paused", "Disabled", S3Fidelity.TieringPrefixFilter("archive/"), (730, "DEEP_ARCHIVE_ACCESS"));
        var want = S3Fidelity.Boto(stored);
        await S3Fidelity.PutTiering(s3, bucket, stored);
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "paused"));
        Ensure(Py.Equal(got, want), $"the 730-day Disabled document must be accepted and read back verbatim {Py.Repr(want)}; got {Py.Repr(got)}");

        var over = S3Fidelity.Tiering("paused", "Disabled", S3Fidelity.TieringPrefixFilter("archive/"), (731, "DEEP_ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, over), "the call succeeded; real AWS rejects it, so there is no error code");
        var err = (error.Code, error.Message);
        Ensure(
            err == ("InvalidAccessTier", "Days specified in DEEP_ARCHIVE_ACCESS tier should not be more than 730."),
            $"DEEP_ARCHIVE_ACCESS at 731 days must be refused even on a Disabled configuration; got {Py.Repr(err)}");

        var entries = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket)).GetValueOrDefault("IntelligentTieringConfigurationList");
        Ensure(
            Py.Equal(entries, new List<object?> { want }),
            $"the refused re-put must leave the stored Disabled document as the only entry {Py.Repr(want)}; " +
            $"List reports {Py.Repr(entries)}");
    }
}
