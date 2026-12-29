// Translated from behavioral/s3/check_sha512_upload_built_by_part_copy_completes_to_the_composite_of_its_range_digests.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sha512-upload-built-by-part-copy-completes-to-the-composite-of-its-range-digests</summary>
[Category("AwsEvaluationSuite")]
public sealed class Sha512UploadBuiltByPartCopyCompletesToTheCompositeOfItsRangeDigests
{
    private const string Check = "sha512-upload-built-by-part-copy-completes-to-the-composite-of-its-range-digests";
    private const int FirstPart = 5 * 1024 * 1024;
    private const int Tail = 70_001;

    /// <summary>
    /// Parts copied into a SHA512 multipart upload each carry the SHA-512 of their source range, and
    /// the completed object reports the SHA-512 of those part digests suffixed -2, as COMPOSITE.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.sha512-upload-built-by-part-copy-completes-to-the-composite-of-its-range-digests")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-pcsha512-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string sourceKey = "inputs/ledger.bin";
        var data = S3CopiedRanges.Blocks(FirstPart + Tail, counter => SHA256.HashData(Encoding.UTF8.GetBytes($"ledger-row-{counter}")));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = sourceKey, InputStream = new MemoryStream(data) });

        const string targetKey = "outputs/ledger-copy.bin";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = targetKey,
            ChecksumAlgorithm = ChecksumAlgorithm.SHA512,
        })).UploadId ?? string.Empty;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, targetKey, uploadId));
        Ensure(
            Encoding.UTF8.GetByteCount(uploadId) is > 0 and <= 1024,
            $"CreateMultipartUpload returned an UploadId of length {uploadId.Length}, expected a non-empty string of at most 1024 bytes");

        (int First, int Last)[] ranges = [(0, FirstPart - 1), (FirstPart, data.Length - 1)];
        var parts = new List<PartETag>();
        for (var number = 1; number <= ranges.Length; number++)
        {
            var (first, last) = ranges[number - 1];
            var result = await S3CopiedRanges.Copy(s3, bucket, targetKey, uploadId, number, sourceKey, first, last);
            var want = B64Sha512(data[first..(last + 1)]);
            Ensure(
                result.ChecksumSHA512 == want,
                $"UploadPartCopy part {number} (bytes {first}-{last}) returned ChecksumSHA512 {Py.Repr(result.ChecksumSHA512)}, expected the SHA-512 of that range {Py.Repr(want)}");
            Ensure(
                S3CopiedRanges.IsPartETag(result.ETag),
                $"UploadPartCopy part {number} returned ETag {Py.Repr(result.ETag)}, expected a quoted 32-digit lowercase hex digest");
            parts.Add(new PartETag { PartNumber = number, ETag = result.ETag, ChecksumSHA512 = result.ChecksumSHA512 });
        }

        var done = await S3Fidelity.Complete(s3, bucket, targetKey, uploadId, [.. parts]);
        var composite = $"{B64Sha512([.. parts.SelectMany(p => Convert.FromBase64String(p.ChecksumSHA512))])}-{parts.Count}";
        Ensure(
            done.ChecksumSHA512 == composite,
            $"CompleteMultipartUpload returned ChecksumSHA512 {Py.Repr(done.ChecksumSHA512)}, expected the composite {Py.Repr(composite)}");
        Ensure(done.ChecksumType?.Value == "COMPOSITE", $"CompleteMultipartUpload returned ChecksumType {Py.Repr(done.ChecksumType?.Value)}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = targetKey, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            (head.ChecksumSHA512, head.ChecksumType?.Value) == (composite, "COMPOSITE"),
            $"HeadObject reported ({Py.Repr(head.ChecksumSHA512)}, {Py.Repr(head.ChecksumType?.Value)}), expected ({Py.Repr(composite)}, 'COMPOSITE')");
        Ensure(head.ChecksumCRC64NVME is null, $"the SHA512 object also reported ChecksumCRC64NVME {Py.Repr(head.ChecksumCRC64NVME)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = targetKey,
            ObjectAttributes = [ObjectAttributes.ObjectParts, ObjectAttributes.ObjectSize],
        });
        List<(int? Number, long? Size, string? Checksum)> listed =
            [.. (attrs.ObjectParts?.Parts ?? []).Select(p => (p.PartNumber, p.Size, p.ChecksumSHA512)).OrderBy(p => p.PartNumber)];
        List<(int? Number, long? Size, string? Checksum)> expectedParts =
            [.. ranges.Select((r, i) => ((int?)(i + 1), (long?)(r.Last - r.First + 1), (string?)B64Sha512(data[r.First..(r.Last + 1)])))];
        Ensure(listed.SequenceEqual(expectedParts), $"GetObjectAttributes listed parts {Py.Repr(listed)}, expected {Py.Repr(expectedParts)}");
        Ensure(attrs.ObjectSize == data.Length, $"GetObjectAttributes ObjectSize {attrs.ObjectSize}, expected {data.Length}");

        var body = await S3Fidelity.GetBytes(s3, bucket, targetKey);
        Ensure(
            body.SequenceEqual(data),
            $"the completed object is {body.Length} bytes (sha256 {Convert.ToHexStringLower(SHA256.HashData(body))}), expected the {data.Length}-byte source");
    }

    private static string B64Sha512(byte[] data) => Convert.ToBase64String(SHA512.HashData(data));
}
