// Translated from behavioral/s3/check_s3_itc_put_rejected_for_archive_access_days_below_ninety.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-archive-access-days-below-ninety</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForArchiveAccessDaysBelowNinety
{
    /// <summary>
    /// ARCHIVE_ACCESS at 89 days is refused InvalidAccessTier (400) with S3's own message and
    /// stores nothing; the 90-day floor itself is accepted and reads back verbatim.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-archive-access-days-below-ninety")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("floor", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("below", "Enabled", null, (89, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(code == "InvalidAccessTier", $"the refused document must be InvalidAccessTier; got {Py.Repr(code)}");
        Ensure(status == 400, $"InvalidAccessTier must carry HTTP 400; got {Py.Repr(status)}");
        Ensure(
            message == "Days specified in ARCHIVE_ACCESS tier should not be less than 90.",
            $"InvalidAccessTier for ARCHIVE_ACCESS at 89 days must carry S3's own message; got {Py.Repr(message)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }
}
