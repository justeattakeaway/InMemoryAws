// Translated from behavioral/s3/check_s3_csvcols_checksum_mode_get_of_a_noncurrent_version_returns_its_own_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-checksum-mode-get-of-a-noncurrent-version-returns-its-own-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsChecksumModeGetOfANoncurrentVersionReturnsItsOwnChecksum
{
    /// <summary>
    /// Each version keeps the checksum it was written with: a SHA-256 CSV overwritten with a CRC32 one.
    ///
    /// A ChecksumMode=ENABLED GET of the first VersionId returns its SHA-256 and no CRC32, while the
    /// current version returns its CRC32 and no SHA-256, so a pinned download verifies its own bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-checksum-mode-get-of-a-noncurrent-version-returns-its-own-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, seed: false);
        var sha = Convert.ToBase64String(SHA256.HashData(SeedBytes));
        var crc = S3Fidelity.Crc32B64(SecondBytes);
        var first = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SeedKey, InputStream = new MemoryStream(SeedBytes), ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SeedKey, InputStream = new MemoryStream(SecondBytes), ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });
        Ensure(
            (first.ChecksumSHA256, second.ChecksumCRC32) == (sha, crc),
            $"each PutObject must acknowledge its own digest {Py.Repr((sha, crc))}; got "
            + Py.Repr((first.ChecksumSHA256, second.ChecksumCRC32)));

        var (body, meta) = await GetBytes(s3, bucket, SeedKey, r => { r.VersionId = first.VersionId; r.ChecksumMode = ChecksumMode.ENABLED; });
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"the first version must serve the seeded bytes; got {Py.Repr(body[..Math.Min(80, body.Length)])}");
        var old = S3Fidelity.ChecksumMembers(meta);
        Ensure(
            Py.Equal(old, new Dictionary<string, string> { ["ChecksumSHA256"] = sha, ["ChecksumType"] = "FULL_OBJECT" }),
            $"the first version reports only the SHA-256 it was written with; got {Py.Repr(old)}");

        (body, meta) = await GetBytes(s3, bucket, SeedKey, r => r.ChecksumMode = ChecksumMode.ENABLED);
        Ensure(body.AsSpan().SequenceEqual(SecondBytes), $"the current version must serve the overwrite; got {Py.Repr(body[..Math.Min(80, body.Length)])}");
        var cur = S3Fidelity.ChecksumMembers(meta);
        Ensure(
            Py.Equal(cur, new Dictionary<string, string> { ["ChecksumCRC32"] = crc, ["ChecksumType"] = "FULL_OBJECT" }),
            $"the current version reports only its own CRC32; got {Py.Repr(cur)}");
    }
}
