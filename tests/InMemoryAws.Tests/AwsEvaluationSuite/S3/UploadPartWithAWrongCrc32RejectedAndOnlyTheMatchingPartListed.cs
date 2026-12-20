// Translated from behavioral/s3/check_upload_part_with_a_wrong_crc32_rejected_and_only_the_matching_part_listed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-with-a-wrong-crc32-rejected-and-only-the-matching-part-listed</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWithAWrongCrc32RejectedAndOnlyTheMatchingPartListed
{
    private const string Check = "upload-part-with-a-wrong-crc32-rejected-and-only-the-matching-part-listed";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// UploadPart whose x-amz-checksum-crc32 does not match the body is refused with 400 BadDigest
    /// and leaves its part number empty; the same part with its true CRC32 is stored and completes.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-with-a-wrong-crc32-rejected-and-only-the-matching-part-listed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "simparity-check", Check, "sim2real-mpucrc-");
        const string key = "archive/segments.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32 })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));

        byte[] first = [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 5 * Mib / 256).SelectMany(b => b)];
        var second = "closing segment of the archive, shorter than the minimum part size"u8.ToArray();
        var (firstCrc, secondCrc) = (S3Fidelity.Crc32B64(first), S3Fidelity.Crc32B64(second));
        var wrongCrc = S3Fidelity.Crc32B64([.. second, (byte)'!']);
        Ensure(wrongCrc != secondCrc, "the altered body's CRC32 collided with the real one");

        Task<UploadPartResponse> Put(int number, byte[] body, string crc) => s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = number,
            InputStream = new MemoryStream(body),
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            ChecksumCRC32 = crc,
        });

        var p1 = await Put(1, first, firstCrc);
        Ensure(p1.ChecksumCRC32 == firstCrc, $"part 1 echoed ChecksumCRC32={Py.Repr(p1.ChecksumCRC32)}, sent {Py.Repr(firstCrc)}");
        var refused = await S3Fidelity.BotoError(() => Put(2, second, wrongCrc), "UploadPart with a wrong CRC32 was accepted");
        var drew = (refused.Status, refused.Code, refused.Message);
        Ensure(
            drew == (400, "BadDigest", "The CRC32 you specified did not match the calculated checksum."),
            $"a mismatched part CRC32 drew {Py.Repr(drew)}");
        var held = await ListedParts(s3, bucket, key, uploadId);
        Ensure(held.SequenceEqual([(1, firstCrc)]), $"after the refused part ListParts showed {Py.Repr(held)}");

        var p2 = await Put(2, second, secondCrc);
        held = await ListedParts(s3, bucket, key, uploadId);
        Ensure(held.SequenceEqual([(1, firstCrc), (2, secondCrc)]), $"after the matching part ListParts showed {Py.Repr(held)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags =
            [
                new PartETag { PartNumber = 1, ETag = p1.ETag, ChecksumCRC32 = firstCrc },
                new PartETag { PartNumber = 2, ETag = p2.ETag, ChecksumCRC32 = secondCrc },
            ],
        });

        var composite = $"{S3Fidelity.Crc32B64([.. Convert.FromBase64String(firstCrc), .. Convert.FromBase64String(secondCrc)])}-2";
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            head.ChecksumCRC32 == composite,
            $"the object's ChecksumCRC32 was {Py.Repr(head.ChecksumCRC32)}, expected the composite {Py.Repr(composite)} over both part checksums");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual([.. first, .. second]), $"the object read back {body.Length} bytes, expected the {first.Length + second.Length} uploaded");
    }

    /// <summary><c>_listed_parts</c>: sorted (PartNumber, ChecksumCRC32), every page.</summary>
    private static async Task<List<(int, string?)>> ListedParts(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        [.. (await S3Fidelity.AllParts(s3, bucket, key, uploadId)).Select(p => (p.PartNumber ?? 0, (string?)p.ChecksumCRC32)).Order()];
}
