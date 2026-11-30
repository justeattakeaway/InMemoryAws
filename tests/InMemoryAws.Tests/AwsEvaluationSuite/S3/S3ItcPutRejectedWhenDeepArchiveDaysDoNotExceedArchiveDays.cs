// Translated from behavioral/s3/check_s3_itc_put_rejected_when_deep_archive_days_do_not_exceed_archive_days.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-when-deep-archive-days-do-not-exceed-archive-days</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedWhenDeepArchiveDaysDoNotExceedArchiveDays
{
    /// <summary>
    /// DEEP_ARCHIVE_ACCESS tied with ARCHIVE_ACCESS at 200/200 days is InvalidAccessTier (400) with
    /// S3's own message and stores nothing; the control, 200 then 201, is accepted and reads back verbatim.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-when-deep-archive-days-do-not-exceed-archive-days")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("ordered", "Enabled", null, (200, "ARCHIVE_ACCESS"), (201, "DEEP_ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("tied", "Enabled", null, (200, "ARCHIVE_ACCESS"), (200, "DEEP_ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(code == "InvalidAccessTier", $"the refused document must be InvalidAccessTier; got {Py.Repr(code)}");
        Ensure(status == 400, $"InvalidAccessTier must carry HTTP 400; got {Py.Repr(status)}");
        Ensure(
            message == "Days specified in DEEP_ARCHIVE_ACCESS should be greater than days specified in ARCHIVE_ACCESS",
            $"InvalidAccessTier for tied 200/200 days must carry S3's own message; got {Py.Repr(message)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }
}
