// Translated from behavioral/s3/check_part_number_get_of_a_composite_sha256_upload_returns_that_parts_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.part-number-get-of-a-composite-sha256-upload-returns-that-parts-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartNumberGetOfACompositeSha256UploadReturnsThatPartsChecksum
{
    private const int Mib = 1024 * 1024;

    // A non-final part must be at least 5 MiB; the final one is short and distinct.
    private static readonly byte[] PartOne = [.. "P1-"u8, .. S3Fidelity.Repeat('x', (5 * Mib) - 3)];
    private static readonly byte[] PartTwo = [.. "second-and-final-part:"u8, .. Enumerable.Range(0, 256).Select(i => (byte)i)];

    /// <summary>
    /// A GET by PartNumber of a composite SHA-256 multipart object returns that part's bytes and
    /// the part's own SHA-256, while a full GET reports the checksum of the part digests with "-2".
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.part-number-get-of-a-composite-sha256-upload-returns-that-parts-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-pnck-");
        const string key = "assembled/two-parts.bin";

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.SHA256 })).UploadId;
        var parts = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, PartOne), (2, PartTwo) })
        {
            var up = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
            });
            var want = S3Fidelity.Sha256B64(body);
            Ensure(up.ChecksumSHA256 == want, $"UploadPart {number} stored SHA-256 {Py.Repr(up.ChecksumSHA256)}, expected {Py.Repr(want)}");
            parts.Add(new PartETag { PartNumber = number, ETag = up.ETag, ChecksumSHA256 = want });
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts });

        var composite = Convert.ToBase64String(SHA256.HashData([.. SHA256.HashData(PartOne), .. SHA256.HashData(PartTwo)])) + "-2";
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA256 == composite, $"HeadObject reported SHA-256 {Py.Repr(head.ChecksumSHA256)}, expected composite {Py.Repr(composite)}");
        Ensure(head.ChecksumType?.Value == "COMPOSITE", $"HeadObject reported ChecksumType {Py.Repr(head.ChecksumType?.Value)}, expected 'COMPOSITE'");

        using (var full = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var whole = await S3Fidelity.ReadBody(full);
            Ensure(whole.AsSpan().SequenceEqual([.. PartOne, .. PartTwo]), $"full GET returned {whole.Length} bytes, not the two parts in order");
            Ensure(full.ChecksumSHA256 == composite, $"full GET reported SHA-256 {Py.Repr(full.ChecksumSHA256)}, expected composite {Py.Repr(composite)}");
        }

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var read = await S3Fidelity.ReadBody(got);
        var total = PartOne.Length + PartTwo.Length;
        Ensure(read.AsSpan().SequenceEqual(PartTwo), $"GET PartNumber=2 returned {read.Length} bytes, not part two");
        Ensure(got.PartsCount == 2, $"GET PartNumber=2 PartsCount was {Py.Repr(got.PartsCount)}");
        Ensure(got.ContentRange == $"bytes {PartOne.Length}-{total - 1}/{total}", $"GET PartNumber=2 Content-Range was {Py.Repr(got.ContentRange)}");
        var partSum = S3Fidelity.Sha256B64(PartTwo);
        Ensure(got.ChecksumSHA256 == partSum, $"GET PartNumber=2 returned SHA-256 {Py.Repr(got.ChecksumSHA256)}, expected the part's own {Py.Repr(partSum)}");
    }
}
