// Translated from behavioral/s3/check_upload_part_copy_into_a_crc32c_upload_records_each_copied_ranges_crc32c_in_the_object_parts.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-into-a-crc32c-upload-records-each-copied-ranges-crc32c-in-the-object-parts</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIntoACrc32cUploadRecordsEachCopiedRangesCrc32cInTheObjectParts
{
    private const int FirstLength = 5 * 1024 * 1024;
    private const int SecondLength = 98_765;

    /// <summary>
    /// Parts copied into a CRC32C upload each get the CRC32C of their copied range; the object then
    /// lists those per-part values, reports their composite checksum, and serves each one per part.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-into-a-crc32c-upload-records-each-copied-ranges-crc32c-in-the-object-parts")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-upc32c-");
        await S3Fidelity.TagBucket(s3, bucket, "multipart-checksums");

        const string originKey = "raw/archive.dat";

        // Chained SHA-256 blocks.
        var block = Encoding.UTF8.GetBytes("archive-seed");
        var origin = S3CopiedRanges.Blocks(FirstLength + SecondLength, _ => block = SHA256.HashData(block));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = originKey, InputStream = new MemoryStream(origin) });

        const string key = "rebuilt/archive.dat";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32C })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        S3CopiedRanges.AssertOpaqueToken(uploadId);

        (int Number, int Start, int End)[] spans = [(1, 0, FirstLength - 1), (2, FirstLength, origin.Length - 1)];
        var partSums = new Dictionary<int, (string Checksum, long Size)>();
        var parts = new List<PartETag>();
        foreach (var (number, start, end) in spans)
        {
            var copied = await S3CopiedRanges.Copy(s3, bucket, key, uploadId, number, originKey, start, end);
            var sum = S3Fidelity.Crc32CB64(origin[start..(end + 1)]);
            partSums[number] = (sum, end - start + 1);
            Ensure(
                copied.ChecksumCRC32C == sum,
                $"UploadPartCopy part {number} answered ChecksumCRC32C {Py.Repr(copied.ChecksumCRC32C)}, expected {Py.Repr(sum)}");
            parts.Add(new PartETag { PartNumber = number, ETag = copied.ETag, ChecksumCRC32C = copied.ChecksumCRC32C });
        }

        var ofParts = S3Fidelity.Crc32CB64([.. Convert.FromBase64String(partSums[1].Checksum), .. Convert.FromBase64String(partSums[2].Checksum)]);
        var composite = $"{ofParts}-2";
        var finished = await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. parts]);
        var seen = (finished.ChecksumCRC32C, finished.ChecksumType?.Value);
        Ensure(
            seen == (composite, "COMPOSITE"),
            $"CompleteMultipartUpload answered {S3Fidelity.Repr(seen)}, expected {S3Fidelity.Repr((composite, "COMPOSITE"))}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectParts, ObjectAttributes.ObjectSize],
        });
        var summary = (attrs.Checksum?.ChecksumCRC32C, attrs.Checksum?.ChecksumType?.Value, attrs.ObjectParts?.TotalPartsCount, attrs.ObjectSize);

        // GetObjectAttributes reports the checksum of checksums without the "-<parts>" suffix.
        Ensure(
            summary == (ofParts, "COMPOSITE", 2, origin.Length),
            $"GetObjectAttributes summary {summary}, expected {(ofParts, "COMPOSITE", 2, origin.Length)}");
        List<(int? Number, string? Checksum, long? Size)> reported =
            [.. (attrs.ObjectParts?.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumCRC32C, p.Size)).OrderBy(p => p.PartNumber)];
        List<(int? Number, string? Checksum, long? Size)> wanted =
            [.. partSums.OrderBy(p => p.Key).Select(p => ((int?)p.Key, (string?)p.Value.Checksum, (long?)p.Value.Size))];
        Ensure(reported.SequenceEqual(wanted), $"ObjectParts listed {Py.Repr(reported)}, expected {Py.Repr(wanted)}");

        foreach (var (number, start, end) in spans)
        {
            using var served = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = number, ChecksumMode = ChecksumMode.ENABLED });
            var chunk = await S3Fidelity.ReadBody(served);
            Ensure(
                chunk.SequenceEqual(origin[start..(end + 1)]),
                $"part {number} read back {chunk.Length} bytes, expected the {end - start + 1} bytes copied from offset {start}");
            var want = partSums[number].Checksum;
            Ensure(
                served.ChecksumCRC32C == want,
                $"GetObject part {number} reported ChecksumCRC32C {Py.Repr(served.ChecksumCRC32C)}, expected {Py.Repr(want)}");
        }
    }
}
