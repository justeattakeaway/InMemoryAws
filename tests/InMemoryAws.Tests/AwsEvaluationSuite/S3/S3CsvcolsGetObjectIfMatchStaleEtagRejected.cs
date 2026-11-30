// Translated from behavioral/s3/check_s3_csvcols_get_object_if_match_stale_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-get-object-if-match-stale-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsGetObjectIfMatchStaleEtagRejected
{
    /// <summary>
    /// GetObject's If-Match compares the literal stored ETag, including a multipart upload's
    /// composite part-count token, and rejects a pre-overwrite ETag once the key is replaced.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-get-object-if-match-stale-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, first) = await Carve(ctx);
        var (body, _) = await GetBytes(s3, bucket, SeedKey, r => r.EtagToMatch = first!.ETag);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"positive control: If-Match on the current ETag serves the object; got {Py.Repr(body[..Math.Min(80, body.Length)])}");

        var secondEtag = await OverwriteMultipart(ctx, bucket);
        Ensure(secondEtag.Contains('-', StringComparison.Ordinal), $"a multipart completion's ETag must carry the part-count suffix; got {Py.Repr(secondEtag)}");
        Ensure(secondEtag != first!.ETag, $"the overwrite must change the ETag; both {Py.Repr(first.ETag)}");

        (body, _) = await GetBytes(s3, bucket, SeedKey, r => r.EtagToMatch = secondEtag);
        Ensure(
            body.AsSpan().SequenceEqual(MpuBytes),
            $"If-Match on the multipart upload's own composite ETag {Py.Repr(secondEtag)} must serve the "
            + $"object by comparing the literal token, not a recomputed hash; got {body.Length} bytes");

        var code = (await S3Fidelity.Error(
            () => S3Fidelity.GetObject(s3, bucket, SeedKey, r => r.EtagToMatch = first.ETag),
            "the call succeeded; real AWS rejects it, so there is no error code")).Code;
        Ensure(code == "PreconditionFailed", $"If-Match on a superseded ETag must be PreconditionFailed; got {Py.Repr(code)}");
    }

    private const int Mib = 1024 * 1024;

    /// <summary>
    /// The overwrite's two parts: the first at the 5 MiB minimum multipart part size, so completion
    /// mints a composite ETag ("&lt;hex&gt;-2") rather than a plain MD5.
    /// </summary>
    private static readonly byte[] MpuPart1 = Pattern("csvcols-mpu-part1", 5 * Mib);
    private static readonly byte[] MpuPart2 = Pattern("csvcols-mpu-part2", 111_111);
    private static readonly byte[] MpuBytes = [.. MpuPart1, .. MpuPart2];

    /// <summary><c>_pattern(tag, size)</c>: the tag's SHA-256 repeated to exactly <paramref name="size"/> bytes.</summary>
    private static byte[] Pattern(string tag, int size)
    {
        var unit = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(tag));
        return [.. Enumerable.Repeat(unit, (size / unit.Length) + 1).SelectMany(u => u).Take(size)];
    }

    /// <summary><c>_overwrite_multipart(ctx, s3, bucket)</c>: replaces the seed with a two-part upload; returns its composite ETag.</summary>
    private static async Task<string> OverwriteMultipart(FidelityContext ctx, string bucket)
    {
        var s3 = ctx.S3;
        var uploadId = await S3Fidelity.StartUpload(ctx, s3, bucket, SeedKey);
        var parts = await S3Fidelity.UploadParts(s3, bucket, SeedKey, uploadId, MpuPart1, MpuPart2);
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = SeedKey, UploadId = uploadId, PartETags = parts });
        return done.ETag;
    }
}
