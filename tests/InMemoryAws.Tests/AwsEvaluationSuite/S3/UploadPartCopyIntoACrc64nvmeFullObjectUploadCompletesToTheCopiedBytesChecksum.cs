// Translated from behavioral/s3/check_upload_part_copy_into_a_crc64nvme_full_object_upload_completes_to_the_copied_bytes_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-into-a-crc64nvme-full-object-upload-completes-to-the-copied-bytes-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIntoACrc64nvmeFullObjectUploadCompletesToTheCopiedBytesChecksum
{
    private const string Check = "upload-part-copy-into-a-crc64nvme-full-object-upload-completes-to-the-copied-bytes-checksum";
    private const int HeadLength = 5 * 1024 * 1024;
    private const int TailLength = 211_337;

    /// <summary>
    /// A part copied into a CRC64NVME full-object upload carries the CRC-64/NVME of the copied range,
    /// and the completed object reports the CRC-64/NVME of all the copied bytes, which it serves intact.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-into-a-crc64nvme-full-object-upload-completes-to-the-copied-bytes-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-upcnvme-");
        await S3Fidelity.TagBucket(s3, bucket, Check[..Math.Min(200, Check.Length)]);

        var source = S3CopiedRanges.Blocks(HeadLength + TailLength, i => SHA256.HashData(Encoding.UTF8.GetBytes($"source-ledger/{i}")));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "incoming/source.bin", InputStream = new MemoryStream(source) });
        const string target = "assembled/target.bin";

        var opened = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = target,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC64NVME,
            ChecksumType = ChecksumType.FULL_OBJECT,
        });
        var uploadId = opened.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, target, uploadId));
        S3CopiedRanges.AssertOpaqueToken(uploadId);
        var declared = (opened.ChecksumAlgorithm?.Value, opened.ChecksumType?.Value);
        Ensure(declared == ("CRC64NVME", "FULL_OBJECT"), $"CreateMultipartUpload answered algorithm/type {S3Fidelity.Repr(declared)}");

        (int First, int Last)[] ranges = [(0, HeadLength - 1), (HeadLength, source.Length - 1)];
        var completed = new List<PartETag>();
        for (var number = 1; number <= ranges.Length; number++)
        {
            var (first, last) = ranges[number - 1];
            var result = await S3CopiedRanges.Copy(s3, bucket, target, uploadId, number, "incoming/source.bin", first, last);
            var want = S3Fidelity.Crc64NvmeB64(source[first..(last + 1)]);
            Ensure(
                result.ChecksumCRC64NVME == want,
                $"copied part {number} reported ChecksumCRC64NVME {Py.Repr(result.ChecksumCRC64NVME)}, expected {Py.Repr(want)} over bytes {first}-{last}");
            completed.Add(new PartETag { PartNumber = number, ETag = result.ETag, ChecksumCRC64NVME = want });
        }

        var listing = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = target, UploadId = uploadId });
        List<(int? Number, long? Size, string? Checksum)> listed =
            [.. (listing.Parts ?? []).Select(p => (p.PartNumber, p.Size, p.ChecksumCRC64NVME)).OrderBy(p => p.PartNumber)];
        List<(int? Number, long? Size, string? Checksum)> expectedParts =
            [.. completed.Select((c, i) => (c.PartNumber, (long?)(ranges[i].Last - ranges[i].First + 1), (string?)c.ChecksumCRC64NVME))];
        Ensure(listed.SequenceEqual(expectedParts), $"ListParts reported {Py.Repr(listed)}, expected {Py.Repr(expectedParts)}");

        var whole = S3Fidelity.Crc64NvmeB64(source);
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = target,
            UploadId = uploadId,
            ChecksumType = ChecksumType.FULL_OBJECT,
            ChecksumCRC64NVME = whole,
            PartETags = completed,
        });
        var closed = (done.ChecksumCRC64NVME, done.ChecksumType?.Value);
        Ensure(
            closed == (whole, "FULL_OBJECT"),
            $"CompleteMultipartUpload answered checksum/type {S3Fidelity.Repr(closed)}, expected {S3Fidelity.Repr((whole, "FULL_OBJECT"))}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = target, ChecksumMode = ChecksumMode.ENABLED });
        var served = (head.ChecksumCRC64NVME, head.ChecksumType?.Value, head.ContentLength);
        Ensure(served == (whole, "FULL_OBJECT", source.Length), $"HeadObject reported {served}, expected {(whole, "FULL_OBJECT", source.Length)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, target);
        Ensure(
            body.SequenceEqual(source),
            $"the assembled object read back {body.Length} bytes with sha256 {Py.Repr(Convert.ToHexStringLower(SHA256.HashData(body)))}, expected the {source.Length} source bytes");
    }
}
