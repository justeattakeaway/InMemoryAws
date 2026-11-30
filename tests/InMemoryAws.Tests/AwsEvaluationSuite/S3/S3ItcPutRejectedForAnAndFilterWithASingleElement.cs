// Translated from behavioral/s3/check_s3_itc_put_rejected_for_an_and_filter_with_a_single_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-an-and-filter-with-a-single-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForAnAndFilterWithASingleElement
{
    /// <summary>
    /// Put whose And filter holds one tag and no prefix is InvalidAnd (400) and leaves an existing
    /// configuration undisturbed; an And of two tags, the smallest legal one, is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-an-and-filter-with-a-single-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", "true", "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("pair", "Enabled", S3Fidelity.TieringAndFilter(null, ("a", "1"), ("b", "2")), (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("lone", "Enabled", S3Fidelity.TieringAndFilter(null, ("a", "1")), (90, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(
            (code, message) == ("InvalidAnd", Message),
            $"the refused document must be InvalidAnd with {Py.Repr(Message)}; got {Py.Repr((code, message))}");
        Ensure(status == 400, $"InvalidAnd must carry HTTP 400; got {Py.Repr(status)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }

    private const string Message = "Number of Prefixes and Tags combined cannot be less than 2. And cannot contain less than 2 elements.";
}
