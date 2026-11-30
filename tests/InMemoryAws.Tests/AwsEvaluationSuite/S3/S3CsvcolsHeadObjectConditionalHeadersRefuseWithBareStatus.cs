// Translated from behavioral/s3/check_s3_csvcols_head_object_conditional_headers_refuse_with_bare_status.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-head-object-conditional-headers-refuse-with-bare-status</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsHeadObjectConditionalHeadersRefuseWithBareStatus
{
    /// <summary>
    /// HeadObject honours If-Match and If-None-Match against the current ETag: 412 and 304 with no body.
    ///
    /// After an overwrite the first ETag is stale, so If-Match on it is 412 and If-None-Match on it returns
    /// the new metadata, while the current ETag flips both answers.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-head-object-conditional-headers-refuse-with-bare-status")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var second = await PutCsv(s3, bucket, SecondBytes);

        var ok = await S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.EtagToMatch = second.ETag);
        var okShape = (ok.ETag, ok.VersionId, ok.ContentLength);
        Ensure(
            okShape == (second.ETag, second.VersionId, (long)SecondBytes.Length),
            $"If-Match on the current ETag must return the current version's metadata; got {Py.Repr(okShape)}");
        var (code, _, message) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.EtagToMatch = first!.ETag));
        Ensure(
            (code, message) == ("412", "Precondition Failed"),
            $"If-Match on the overwritten ETag must be a bare 412 Precondition Failed on HEAD; got {Py.Repr((code, message))}");

        var fresh = await S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.EtagToNotMatch = first!.ETag);
        Ensure(
            (fresh.ETag, fresh.VersionId) == (second.ETag, second.VersionId),
            $"If-None-Match on the stale ETag must return the current metadata; got {Py.Repr((fresh.ETag, fresh.VersionId))}");
        (code, _, message) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.EtagToNotMatch = second.ETag));
        Ensure(
            (code, message) == ("304", "Not Modified"),
            $"If-None-Match on the current ETag must be a bare 304 Not Modified on HEAD; got {Py.Repr((code, message))}");
    }
}
