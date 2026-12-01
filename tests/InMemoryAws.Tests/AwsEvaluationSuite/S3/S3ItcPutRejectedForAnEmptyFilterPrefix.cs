// Translated from behavioral/s3/check_s3_itc_put_rejected_for_an_empty_filter_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-an-empty-filter-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForAnEmptyFilterPrefix
{
    /// <summary>
    /// Put with Filter.Prefix set to the empty string is InvalidPrefix (400) and leaves an existing
    /// configuration undisturbed; a real prefix is accepted. Unlike a lifecycle rule, where `Prefix: ""`
    /// is a legal whole-bucket filter, Intelligent-Tiering must name a non-empty prefix or omit it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-an-empty-filter-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("docs", "Enabled", S3Fidelity.TieringPrefixFilter("documents/"), (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("empty", "Enabled", S3Fidelity.TieringPrefixFilter(""), (90, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(
            (code, message) == ("InvalidPrefix", Message),
            $"the refused document must be InvalidPrefix with {Py.Repr(Message)}; got {Py.Repr((code, message))}");
        Ensure(status == 400, $"InvalidPrefix must carry HTTP 400; got {Py.Repr(status)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }

    private const string Message = "Filter Prefix should be set to a valid non-empty value or not set at all.";
}
