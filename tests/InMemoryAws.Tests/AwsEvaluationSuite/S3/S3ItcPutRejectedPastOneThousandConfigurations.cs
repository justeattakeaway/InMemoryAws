// Translated from behavioral/s3/check_s3_itc_put_rejected_past_one_thousand_configurations.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-past-one-thousand-configurations</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedPastOneThousandConfigurations
{
    /// <summary>
    /// The 1001st configuration on a bucket is TooManyConfigurations (400); re-putting an existing Id is not.
    /// A bucket holds at most 1000 Intelligent-Tiering configurations, counting distinct Ids rather
    /// than Put calls.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-past-one-thousand-configurations")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real-check", "s3-itc-put-rejected-past-one-thousand-configurations", "sim2real-scn-itc-max-");
        // The check spreads its 1000 Puts over eight threads only to save wall-clock time; here they run in turn.
        for (var i = 0; i < 1000; i++)
        {
            await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering($"c{i:D4}", "Enabled", null, (90, "ARCHIVE_ACCESS")));
        }

        Ensure((await S3Fidelity.TieringConfigs(s3, bucket)).Count == 1000, "all 1000 configurations must be stored before the limit is probed");
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering("c1000", "Enabled", null, (90, "ARCHIVE_ACCESS"))),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(error.Code == "TooManyConfigurations", $"the 1001st Id must be TooManyConfigurations; got {Py.Repr(error.Code)}");
        Ensure((int)error.StatusCode == 400, $"TooManyConfigurations must carry HTTP 400; got {Py.Repr((int)error.StatusCode)}");
        Ensure(error.Message == LimitMessage, $"TooManyConfigurations must carry the limit message; got {Py.Repr(error.Message)}");
        var replaced = S3Fidelity.Tiering("c0000", "Disabled", null, (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTiering(s3, bucket, replaced); // the positive control: a replace at the limit is accepted
        var got = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "c0000"));
        Ensure(Py.Equal(got, S3Fidelity.Boto(replaced)), $"a replace at the limit must be stored; got {Py.Repr(got)}");
        Ensure((await S3Fidelity.TieringConfigs(s3, bucket)).Count == 1000, "the refused Id must not have been stored");
    }

    private const string LimitMessage = "You have attempted to create more configurations than the 1000 allowed.";
}
