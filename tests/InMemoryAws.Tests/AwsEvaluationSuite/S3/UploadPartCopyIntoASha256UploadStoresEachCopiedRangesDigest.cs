// Translated from behavioral/s3/check_upload_part_copy_into_a_sha256_upload_stores_each_copied_ranges_digest.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-into-a-sha256-upload-stores-each-copied-ranges-digest</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyIntoASha256UploadStoresEachCopiedRangesDigest
{
    private const string Check = "upload-part-copy-into-a-sha256-upload-stores-each-copied-ranges-digest";
    private const string SourceKey = "staging/raw-capture.bin";
    private const string TargetKey = "published/capture-copy.bin";
    private const int First = 5 * 1024 * 1024; // every part but the last must be at least 5 MiB

    private static byte[] Capture => [.. Enumerable.Range(0, First + 700_001).Select(i => (byte)((i * 13 + (i >> 9)) % 256))];

    /// <summary>
    /// UploadPartCopy into a SHA256 multipart upload makes S3 hash each copied byte range itself:
    /// the part reports, lists and completes with that range's SHA-256, composed into the object's.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-into-a-sha256-upload-stores-each-copied-ranges-digest")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-copypartsum-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var capture = Capture;

        // The source carries no SHA-256 of its own, so the part digests can only come from the copy.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = SourceKey, InputStream = new MemoryStream(capture), ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });
        var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = TargetKey, ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        var uploadId = upload.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, TargetKey, uploadId));
        Ensure(upload.ChecksumAlgorithm?.Value == "SHA256", $"CreateMultipartUpload answered ChecksumAlgorithm {Py.Repr(upload.ChecksumAlgorithm?.Value)}");

        (int Lo, int Hi)[] slices = [(0, First - 1), (First, capture.Length - 1)];
        var expected = slices.Select(s => SHA256.HashData(capture.AsSpan(s.Lo, s.Hi - s.Lo + 1))).ToList();
        var manifest = new List<PartETag>();
        for (var number = 1; number <= slices.Length; number++)
        {
            var (lo, hi) = slices[number - 1];
            var copied = await s3.CopyPartAsync(new CopyPartRequest
            {
                SourceBucket = bucket,
                SourceKey = SourceKey,
                DestinationBucket = bucket,
                DestinationKey = TargetKey,
                UploadId = uploadId,
                PartNumber = number,
                FirstByte = lo,
                LastByte = hi,
            });
            var want = Convert.ToBase64String(expected[number - 1]);
            Ensure(
                copied.ChecksumSHA256 == want,
                $"part {number} copied bytes {lo}-{hi} and reported ChecksumSHA256 {Py.Repr(copied.ChecksumSHA256)}, expected {Py.Repr(want)}");
            manifest.Add(new PartETag { PartNumber = number, ETag = copied.ETag, ChecksumSHA256 = copied.ChecksumSHA256 });
        }

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = TargetKey, UploadId = uploadId })).Parts ?? [];
        var seen = listed.Select(p => (p.PartNumber ?? 0, (string?)p.ChecksumSHA256, p.Size ?? 0)).ToList();
        var wanted = slices.Select((s, i) => (i + 1, (string?)Convert.ToBase64String(expected[i]), (long)(s.Hi - s.Lo + 1))).ToList();
        Ensure(seen.SequenceEqual(wanted), $"ListParts reported {Py.Repr(seen)}, expected {Py.Repr(wanted)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = TargetKey, UploadId = uploadId, PartETags = manifest });
        var composite = $"{Convert.ToBase64String(SHA256.HashData([.. expected.SelectMany(d => d)]))}-{slices.Length}";
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = TargetKey, ChecksumMode = ChecksumMode.ENABLED });
        var summary = (head.ChecksumSHA256, head.ChecksumType?.Value, head.ContentLength);
        Ensure(
            summary == (composite, "COMPOSITE", capture.Length),
            $"HeadObject reported {Py.Repr(summary)}, expected {Py.Repr((composite, "COMPOSITE", capture.Length))}");
        var body = await S3Fidelity.GetBytes(s3, bucket, TargetKey);
        Ensure(
            SHA256.HashData(body).SequenceEqual(SHA256.HashData(capture)),
            $"the assembled object reads {body.Length} bytes that differ from the {capture.Length}-byte source");
    }
}
