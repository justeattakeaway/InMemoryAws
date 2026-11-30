// Translated from behavioral/s3/check_s3_itc_put_rejected_for_a_config_id_over_sixty_four_characters.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-a-config-id-over-sixty-four-characters</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForAConfigIdOverSixtyFourCharacters
{
    /// <summary>
    /// A 65-character Id is refused InvalidConfigId (400, exact message) and stores nothing;
    /// S3's message says "less than 64", but a 64-character Id is stored, which the control asserts.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-a-config-id-over-sixty-four-characters")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering(new string('c', 64), "Enabled", null, (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering(new string('d', 65), "Enabled", null, (90, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(code == "InvalidConfigId", $"the refused document must be InvalidConfigId; got {Py.Repr(code)}");
        Ensure(status == 400, $"InvalidConfigId must carry HTTP 400; got {Py.Repr(status)}");
        Ensure(
            message == InvalidIdMessage,
            $"the InvalidConfigId refusal must carry the exact message {Py.Repr(InvalidIdMessage)}; " +
            $"got {Py.Repr(message)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }

    /// <summary>The exact message S3 returns with this refusal.</summary>
    private const string InvalidIdMessage = "Config Id should be more than 1 character and less than 64 characters in length.";
}
