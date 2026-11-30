// Translated from behavioral/s3/check_s3_csvcols_ranged_get_returns_only_the_header_line.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-ranged-get-returns-only-the-header-line</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsRangedGetReturnsOnlyTheHeaderLine
{
    /// <summary>
    /// A Range GET for exactly the header's byte span returns only the header line, with Content-Range
    /// naming that slice against the object's real total size: the bytes served must be the bytes an
    /// earlier PutObject stored, not a normalised or truncated echo.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-ranged-get-returns-only-the-header-line")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx);
        var seed = SeedBytes;
        var header = seed[..Array.IndexOf(seed, (byte)'\n')];
        var end = header.Length - 1;
        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.ByteRange = new ByteRange($"bytes=0-{end}"));
        Ensure(body.AsSpan().SequenceEqual(header), $"the range must return exactly the header line {Py.Repr(header)}; got {Py.Repr(body)}");
        Ensure(
            meta.ContentRange == $"bytes 0-{end}/{seed.Length}",
            $"Content-Range must name the slice and the full size; got {Py.Repr(meta.ContentRange)}");
        Ensure(meta.ContentLength == header.Length, $"ContentLength must be the slice length; got {meta.ContentLength}");
        Ensure(
            System.Text.Encoding.UTF8.GetString(body).Split(',').SequenceEqual(Header),
            $"the header line parses to {Py.Repr(Header)}; got {Py.Repr(body)}");
    }
}
