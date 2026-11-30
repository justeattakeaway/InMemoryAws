// Translated from behavioral/s3/check_s3_itc_put_rejected_for_a_duplicate_access_tier.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-a-duplicate-access-tier</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForADuplicateAccessTier
{
    /// <summary>
    /// Put naming ARCHIVE_ACCESS twice is InvalidAccessTier (400), even with two legal day counts;
    /// the refused document changes nothing already stored.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-a-duplicate-access-tier")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("both-once", "Enabled", null, (90, "ARCHIVE_ACCESS"), (180, "DEEP_ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("twice", "Enabled", null, (90, "ARCHIVE_ACCESS"), (100, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(code == "InvalidAccessTier", $"the refused document must be InvalidAccessTier; got {Py.Repr(code)}");
        Ensure(status == 400, $"InvalidAccessTier must carry HTTP 400; got {Py.Repr(status)}");
        Ensure(
            message == "All Access Tiers in a configuration must be unique. Found duplicate entry for ARCHIVE_ACCESS.",
            $"InvalidAccessTier for a duplicate ARCHIVE_ACCESS must carry S3's own message; got {Py.Repr(message)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }
}
