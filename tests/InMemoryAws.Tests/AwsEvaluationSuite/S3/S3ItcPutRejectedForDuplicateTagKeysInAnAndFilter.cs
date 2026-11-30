// Translated from behavioral/s3/check_s3_itc_put_rejected_for_duplicate_tag_keys_in_an_and_filter.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-put-rejected-for-duplicate-tag-keys-in-an-and-filter</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcPutRejectedForDuplicateTagKeysInAnAndFilter
{
    /// <summary>
    /// Put whose And filter repeats a tag key with two values is InvalidAnd (400).
    /// Tag keys inside one And must be unique; two values for one key can never both match an object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-put-rejected-for-duplicate-tag-keys-in-an-and-filter")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-neg-");
        var control = S3Fidelity.Tiering("scenario-shape", "Enabled", S3Fidelity.TieringAndFilter("documents/", ("department", "finance")), (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTieringControl(s3, bucket, control);
        var bad = S3Fidelity.Tiering("dup-keys", "Enabled", S3Fidelity.TieringAndFilter(null, (DupKey, "finance"), (DupKey, "legal")), (90, "ARCHIVE_ACCESS"));
        var error = await S3Fidelity.Error(() => S3Fidelity.PutTiering(s3, bucket, bad), "the call succeeded; real AWS rejects it, so there is no error code");
        var (code, status, message) = (error.Code, (int)error.StatusCode, error.Message);
        Ensure(code == "InvalidAnd", $"the refused document must be InvalidAnd; got {Py.Repr(code)}");
        Ensure(
            message == $"All Tag Keys in an And must be unique. Found duplicate entry for {DupKey}.",
            $"InvalidAnd must name the duplicated key; got {Py.Repr(message)}");
        Ensure(status == 400, $"InvalidAnd must carry HTTP 400; got {Py.Repr(status)}");
        await S3Fidelity.EnsureTieringStoredNothing(s3, bucket, control.IntelligentTieringId);
    }

    private const string DupKey = "department";
}
