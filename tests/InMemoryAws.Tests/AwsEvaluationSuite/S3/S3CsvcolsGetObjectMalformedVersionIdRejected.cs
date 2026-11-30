// Translated from behavioral/s3/check_s3_csvcols_get_object_malformed_version_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-malformed-version-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectMalformedVersionIdRejected
{
    /// <summary>
    /// A malformed VersionId is rejected on GetObject and HeadObject, but not identically.
    ///
    /// GetObject's XML error body carries the specific code InvalidArgument; HeadObject never
    /// returns a body, so the same malformed id collapses to a bare HTTP 400 with no error code.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-malformed-version-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, put) = await Carve(ctx);
        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.VersionId = put!.VersionId);
        Ensure(
            body.AsSpan().SequenceEqual(SeedBytes) && meta.VersionId == put!.VersionId,
            $"positive control: the real VersionId serves the seed; got version {Py.Repr(meta.VersionId)}");
        var (code, _, _) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, SeedKey, r => r.VersionId = "not-a-version"));
        Ensure(code == "InvalidArgument", $"a malformed VersionId must be rejected InvalidArgument; got {Py.Repr(code)}");
        var (headCode, _, _) = await S3Fidelity.BotoError(() => S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.VersionId = "not-a-version"));
        Ensure(
            headCode == "400",
            "HeadObject carries no body, so a malformed VersionId surfaces as a bare HTTP 400, "
            + $"not a named error code; got {Py.Repr(headCode)}");
    }
}
