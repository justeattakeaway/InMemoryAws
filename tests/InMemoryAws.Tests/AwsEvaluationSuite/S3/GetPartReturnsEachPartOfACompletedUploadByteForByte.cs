// Translated from behavioral/s3/check_get_part_returns_each_part_of_a_completed_upload_byte_for_byte.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-returns-each-part-of-a-completed-upload-byte-for-byte</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartReturnsEachPartOfACompletedUploadByteForByte
{
    private const string Check = "get-part-returns-each-part-of-a-completed-upload-byte-for-byte";
    private const int MinPart = 5 * 1024 * 1024; // every part but the last must be at least 5 MiB

    /// <summary>
    /// GetPart on a completed two-part upload returns each part's exact bytes, its upload ETag and
    /// CRC32, status COMPLETED, and a byte range within the second part.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-returns-each-part-of-a-completed-upload-byte-for-byte")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpart-");
        const string key = "assembled/object.bin";
        await S3Fidelity.TagBucket(s3, bucket, Check);
        byte[][] parts = [RandomNumberGenerator.GetBytes(MinPart), RandomNumberGenerator.GetBytes(4096)];
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32 })).UploadId;
        var etags = new List<string>();
        for (var number = 1; number <= parts.Length; number++)
        {
            var output = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(parts[number - 1]),
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            });
            etags.Add(output.ETag);
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = [.. etags.Select((e, i) => new PartETag { PartNumber = i + 1, ETag = e, ChecksumCRC32 = S3Fidelity.Crc32B64(parts[i]) })],
        });

        for (var number = 1; number <= parts.Length; number++)
        {
            var data = parts[number - 1];
            var (got, body) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, number, checksumMode: true);
            Ensure(body.SequenceEqual(data), $"part {number}: {body.Length} bytes came back, expected the {data.Length} uploaded bytes");
            Ensure(got.ContentLength == data.Length, $"part {number} ContentLength {Py.Repr(got.ContentLength)}");
            Ensure(got.ETag == etags[number - 1], $"part {number} ETag {Py.Repr(got.ETag)}, UploadPart returned {Py.Repr(etags[number - 1])}");
            Ensure(got.MultipartUploadStatus?.Value == "COMPLETED", $"part {number} status {Py.Repr(got.MultipartUploadStatus?.Value)}");
            Ensure(
                got.ChecksumCRC32 == S3Fidelity.Crc32B64(data),
                $"part {number} CRC32 {Py.Repr(got.ChecksumCRC32)}, expected {Py.Repr(S3Fidelity.Crc32B64(data))}");
        }

        var (ranged, window) = await S3Fidelity.GetPart(s3, bucket, key, uploadId, 2, "bytes=100-199");
        Ensure(window.SequenceEqual(parts[1][100..200]), $"the ranged read returned {window.Length} non-matching bytes");
        Ensure(ranged.ContentRange == $"bytes 100-199/{parts[1].Length}", $"ContentRange {Py.Repr(ranged.ContentRange)}");
        var whole = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(whole.SequenceEqual([.. parts[0], .. parts[1]]), $"the object is {whole.Length} bytes, not the two parts joined");
    }
}
