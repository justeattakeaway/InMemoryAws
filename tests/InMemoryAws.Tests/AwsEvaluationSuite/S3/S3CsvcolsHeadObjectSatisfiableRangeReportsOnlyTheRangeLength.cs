// Translated from behavioral/s3/check_s3_csvcols_head_object_satisfiable_range_reports_only_the_range_length.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-head-object-satisfiable-range-reports-only-the-range-length</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsHeadObjectSatisfiableRangeReportsOnlyTheRangeLength
{
    /// <summary>
    /// HeadObject with a satisfiable Range reports that range's ContentLength and the object's own ETag.
    ///
    /// A client sizes the header-line read before downloading; only ContentLength may change, and the
    /// ranged GET that follows must return exactly that many bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-head-object-satisfiable-range-reports-only-the-range-length")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, put) = await Carve(ctx);
        var seed = SeedBytes;
        var headerLen = Array.IndexOf(seed, (byte)'\n') + 1;
        var rng = $"bytes=0-{headerLen - 1}";

        var full = await s3.GetObjectMetadataAsync(bucket, SeedKey);
        Ensure(
            full.ContentLength == seed.Length,
            $"a plain HEAD must report the whole object, {seed.Length} bytes; got {full.ContentLength}");

        var ranged = await S3Fidelity.HeadObject(s3, bucket, SeedKey, r => r.Range = rng);
        Ensure(
            ranged.ContentLength == headerLen,
            $"HEAD with Range {Py.Repr(rng)} must report the range's {headerLen} bytes, not the object's "
            + $"{seed.Length}; got {ranged.ContentLength}");
        var shape = (ranged.ETag, ranged.VersionId, ranged.Headers.ContentType);
        Ensure(
            shape == (put!.ETag, put.VersionId, "text/csv"),
            "a ranged HEAD changes only ContentLength: ETag, VersionId and ContentType stay the object's "
            + $"{Py.Repr((put.ETag, put.VersionId, "text/csv"))}; got {Py.Repr(shape)}");

        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.ByteRange = new ByteRange(rng));
        Ensure(
            body.AsSpan().SequenceEqual(seed.AsSpan(0, headerLen)),
            $"the ranged GET must return exactly the header line {Py.Repr(seed[..headerLen])}; got {Py.Repr(body)}");
        Ensure(
            meta.ContentLength == ranged.ContentLength,
            "the ranged GET's ContentLength must equal what the ranged HEAD announced "
            + $"({ranged.ContentLength}); got {meta.ContentLength}");
    }
}
