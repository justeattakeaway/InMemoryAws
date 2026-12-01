// Translated from behavioral/s3/check_s3_csvcols_ranged_get_of_a_noncurrent_version_clamps_to_that_versions_size.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-ranged-get-of-a-noncurrent-version-clamps-to-that-versions-size</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsRangedGetOfANoncurrentVersionClampsToThatVersionsSize
{
    /// <summary>
    /// A Range spanning past a noncurrent version's last byte clamps to THAT version's end and size,
    /// not the current, longer version's, even though the same span is fully satisfiable there.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-ranged-get-of-a-noncurrent-version-clamps-to-that-versions-size")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var second = await PutCsv(s3, bucket, SecondBytes);
        var (seed, secondBytes) = (SeedBytes, SecondBytes);
        var (oldSize, newSize) = (seed.Length, secondBytes.Length);
        var (start, end) = (oldSize - 10, oldSize + 30);
        Ensure(end < newSize - 1, "test setup: the span must stay fully inside the current version");
        var span = $"bytes={start}-{end}";

        var (clamped, meta) = await GetBytes(s3, bucket, SeedKey, r => { r.VersionId = first!.VersionId; r.ByteRange = new ByteRange(span); });
        var got = (clamped, meta.ContentRange, meta.VersionId);
        Ensure(
            Py.Equal(got, (seed[start..oldSize], $"bytes {start}-{oldSize - 1}/{oldSize}", first!.VersionId)),
            $"{Py.Repr(span)} on the first, {oldSize}-byte version must clamp to ITS last byte, not read into "
            + $"bytes only the overwrite has; got {Py.Repr(got)}");
        Ensure(
            meta.ContentLength == clamped.Length && clamped.Length == oldSize - start,
            $"ContentLength must be the clamped length ({oldSize - start}), not the requested "
            + $"{end - start + 1}; got {meta.ContentLength}");

        var (full, meta2) = await GetBytes(s3, bucket, SeedKey, r => r.ByteRange = new ByteRange(span));
        var got2 = (full, meta2.ContentRange, meta2.VersionId);
        Ensure(
            Py.Equal(got2, (secondBytes[start..(end + 1)], $"bytes {start}-{end}/{newSize}", second.VersionId)),
            $"the identical {Py.Repr(span)} against the current, {newSize}-byte version must be served in "
            + $"full, unclamped; got {Py.Repr(got2)}");
    }
}
