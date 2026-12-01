// Translated from behavioral/s3/check_get_object_part_number_with_checksum_mode_returns_that_parts_own_sha256.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-part-number-with-checksum-mode-returns-that-parts-own-sha256</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectPartNumberWithChecksumModeReturnsThatPartsOwnSha256
{
    private const string Check = "get-object-part-number-with-checksum-mode-returns-that-parts-own-sha256";
    private const string Key = "media/clip.bin";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// A part-number GET with checksum mode on a SHA-256 multipart object returns that part's
    /// bytes, its byte range, the object's part count and the SHA-256 of that part alone.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-part-number-with-checksum-mode-returns-that-parts-own-sha256")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-partck-");
        var first = new byte[5 * 1024 * 1024];
        for (var i = 0; i < 5 * 1024; i++)
        {
            first.AsSpan(i * 1024, 1024).Fill((byte)(65 + (i % 26)));
        }

        var second = new byte[13 + (256 * 12)];
        "tail-segment:"u8.CopyTo(second);
        for (var i = 0; i < 256 * 12; i++)
        {
            second[13 + i] = (byte)(i % 256);
        }

        Ensure(first.Length == 5 * Mib, $"the first part is {first.Length} bytes, expected 5 MiB");
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.SHA256 })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, Key, uploadId));
        var done = new List<PartETag>();
        foreach (var (number, chunk) in new[] { (1, first), (2, second) })
        {
            var sent = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(chunk),
                ChecksumAlgorithm = ChecksumAlgorithm.SHA256,
            });
            done.Add(new PartETag { PartNumber = number, ETag = sent.ETag, ChecksumSHA256 = sent.ChecksumSHA256 });
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartETags = done });
        var total = first.Length + second.Length;
        var spans = new[] { (1, 0, first.Length - 1, first), (2, first.Length, total - 1, second) };
        foreach (var (number, lo, hi, chunk) in spans)
        {
            using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, PartNumber = number, ChecksumMode = ChecksumMode.ENABLED });
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.AsSpan().SequenceEqual(chunk), $"part {number} returned {data.Length} bytes that differ from the {chunk.Length} uploaded");
            Ensure(
                got.ContentRange == $"bytes {lo}-{hi}/{total}",
                $"part {number} ContentRange was {Py.Repr(got.ContentRange)}, expected 'bytes {lo}-{hi}/{total}'");
            Ensure(got.PartsCount == 2, $"part {number} reported PartsCount {Py.Repr(got.PartsCount)}, expected 2");
            var own = S3Fidelity.Sha256B64(chunk);
            Ensure(got.ChecksumSHA256 == own, $"part {number} carried ChecksumSHA256 {Py.Repr(got.ChecksumSHA256)}, expected that part's {Py.Repr(own)}");
        }
    }
}
