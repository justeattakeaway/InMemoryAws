// Translated from behavioral/s3/check_part_number_get_of_a_full_object_crc32_upload_returns_no_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.part-number-get-of-a-full-object-crc32-upload-returns-no-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartNumberGetOfAFullObjectCrc32UploadReturnsNoChecksum
{
    private const int Mib = 1024 * 1024;
    private static readonly byte[] PartOne = [.. "F1-"u8, .. S3Fidelity.Repeat('y', (5 * Mib) - 3)];
    private static readonly byte[] PartTwo = [.. "tail-part-of-a-full-object-upload:"u8, .. Enumerable.Range(0, 200).Select(i => (byte)i)];

    /// <summary>
    /// A FULL_OBJECT CRC32 multipart upload reports the CRC32 of the whole byte stream on a full
    /// GET, while a GET by PartNumber serves only that part's bytes and reports no checksum.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.part-number-get-of-a-full-object-crc32-upload-returns-no-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-fock-");
        const string key = "assembled/full-object.bin";

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            ChecksumType = ChecksumType.FULL_OBJECT,
        })).UploadId;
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
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            });
            parts.Add(new PartETag { PartNumber = number, ETag = up.ETag, ChecksumCRC32 = up.ChecksumCRC32 });
        }

        byte[] all = [.. PartOne, .. PartTwo];
        var wholeCrc = S3Fidelity.Crc32B64(all);
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = parts,
            ChecksumCRC32 = wholeCrc,
            ChecksumType = ChecksumType.FULL_OBJECT,
        });
        Ensure(done.ChecksumCRC32 == wholeCrc, $"CompleteMultipartUpload stored CRC32 {Py.Repr(done.ChecksumCRC32)}, expected the whole-stream {Py.Repr(wholeCrc)}");

        using (var whole = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var wholeBody = await S3Fidelity.ReadBody(whole);
            Ensure(wholeBody.AsSpan().SequenceEqual(all), $"full GET returned {wholeBody.Length} bytes");
            Ensure(
                (whole.ChecksumCRC32, whole.ChecksumType?.Value) == (wholeCrc, "FULL_OBJECT"),
                $"full GET reported CRC32 {Py.Repr(whole.ChecksumCRC32)} type {Py.Repr(whole.ChecksumType?.Value)}, expected {Py.Repr(wholeCrc)} FULL_OBJECT");
        }

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var read = await S3Fidelity.ReadBody(got);
        Ensure(read.AsSpan().SequenceEqual(PartTwo), $"GET PartNumber=2 returned {read.Length} bytes, not part two");
        Ensure(got.PartsCount == 2, $"GET PartNumber=2 PartsCount was {Py.Repr(got.PartsCount)}");
        var sums = S3Fidelity.ChecksumMembers(got);
        Ensure(sums.Count == 0, $"GET PartNumber=2 returned checksum fields {Py.Repr(sums)}; expected none");
    }
}
