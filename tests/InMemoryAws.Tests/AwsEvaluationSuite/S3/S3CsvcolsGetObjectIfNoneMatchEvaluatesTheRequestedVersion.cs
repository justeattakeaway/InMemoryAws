// Translated from behavioral/s3/check_s3_csvcols_get_object_if_none_match_evaluates_the_requested_version.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-if-none-match-evaluates-the-requested-version</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectIfNoneMatchEvaluatesTheRequestedVersion
{
    /// <summary>
    /// If-None-Match is compared with the version the GET names: the first ETag is 304 on its own VersionId.
    ///
    /// After an overwrite the same old ETag serves the new CSV on a plain GET, so a cache holding a pinned
    /// version revalidates against that version, not against whatever is current.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-if-none-match-evaluates-the-requested-version")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var second = await PutCsv(s3, bucket, SecondBytes);
        Ensure(first!.ETag != second.ETag, $"two different bodies must carry different ETags; both were {Py.Repr(first.ETag)}");

        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.EtagToNotMatch = first.ETag);
        Ensure(
            body.AsSpan().SequenceEqual(SecondBytes) && meta.VersionId == second.VersionId,
            "the first ETag no longer matches the current version, so a plain GET must serve the "
            + $"overwrite {Py.Repr(second.VersionId)}; got {body.Length} bytes of version {Py.Repr(meta.VersionId)}");

        (body, meta) = await GetBytes(s3, bucket, SeedKey, r => { r.VersionId = first.VersionId; r.EtagToNotMatch = second.ETag; });
        Ensure(
            body.AsSpan().SequenceEqual(SeedBytes) && meta.ETag == first.ETag,
            "a non-matching If-None-Match on the pinned first version must serve that version's bytes and "
            + $"ETag {Py.Repr(first.ETag)}; got {body.Length} bytes with ETag {Py.Repr(meta.ETag)}");

        var (code, _, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, SeedKey, r => { r.VersionId = first.VersionId; r.EtagToNotMatch = first.ETag; }));
        Ensure(
            (code, message) == ("304", "Not Modified"),
            $"If-None-Match on the pinned version's own ETag must answer 304 Not Modified; got {Py.Repr((code, message))}");
    }
}
