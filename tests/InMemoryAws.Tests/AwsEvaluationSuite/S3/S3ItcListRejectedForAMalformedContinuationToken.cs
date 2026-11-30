// Translated from behavioral/s3/check_s3_itc_list_rejected_for_a_malformed_continuation_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-list-rejected-for-a-malformed-continuation-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcListRejectedForAMalformedContinuationToken
{
    /// <summary>
    /// List with a ContinuationToken S3 never issued is MalformedContinuationToken (400); the same
    /// listing without a token, the control, lists the one configuration that exists.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-list-rejected-for-a-malformed-continuation-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-itc-tok-");
        await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering("one", "Enabled", null, (90, "ARCHIVE_ACCESS")));
        var ids = await S3Fidelity.TieringPageIds(s3, bucket);
        Ensure(ids.SequenceEqual(["one"]), $"the tokenless control must list the one configuration; got {Py.Repr(ids)}");
        var error = await S3Fidelity.Error(
            () => S3Fidelity.ListTieringPage(s3, bucket, "not-a-token-s3-issued"),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            (error.Code, error.Message) == ("MalformedContinuationToken", Message),
            $"a forged token must be MalformedContinuationToken with {Py.Repr(Message)}; got {Py.Repr((error.Code, error.Message))}");
        Ensure((int)error.StatusCode == 400, $"MalformedContinuationToken must carry HTTP 400; got {Py.Repr((int)error.StatusCode)}");
    }

    private const string Message = "The continuation-token you provided invalid.";
}
