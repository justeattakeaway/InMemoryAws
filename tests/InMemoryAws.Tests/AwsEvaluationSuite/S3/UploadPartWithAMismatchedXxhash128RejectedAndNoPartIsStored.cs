// Translated from behavioral/s3/check_upload_part_with_a_mismatched_xxhash128_rejected_and_no_part_is_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-with-a-mismatched-xxhash128-rejected-and-no-part-is-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWithAMismatchedXxhash128RejectedAndNoPartIsStored
{
    private const string Check = "upload-part-with-a-mismatched-xxhash128-rejected-and-no-part-is-stored";
    private const string Key = "uploads/sensor-dump.raw";

    /// <summary>
    /// UploadPart refuses a part whose XXHASH128 header does not match its bytes with BadDigest and
    /// stores nothing under that number; the same part with its own digest is then stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-with-a-mismatched-xxhash128-rejected-and-no-part-is-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-bx128-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128 })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, Key, uploadId));

        byte[] chunk = [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 12).SelectMany(b => b)];
        byte[] altered = [.. chunk[..^1], 0];

        Task<UploadPartResponse> Send(string digest) => s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            PartNumber = 3,
            InputStream = new MemoryStream(chunk),
            ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128,
            ChecksumXXHASH128 = digest,
        });

        var refused = await S3Fidelity.BotoError(() => Send(DigestB64(altered)), "UploadPart stored a part whose XXHASH128 does not match its bytes");
        var got = (refused.Code, refused.Message, refused.Status);
        var want = ("BadDigest", "The XXHASH128 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"UploadPart with a mismatched XXHASH128: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var stored = await StoredParts(s3, bucket, uploadId);
        Ensure(stored.Count == 0, $"after the refused part ListParts holds {StoredRepr(stored)}, expected no parts");

        var accepted = await Send(DigestB64(chunk));
        Ensure(
            accepted.ChecksumXXHASH128 == DigestB64(chunk),
            $"UploadPart with the matching digest returned {Py.Repr(accepted.ChecksumXXHASH128)}, expected {Py.Repr(DigestB64(chunk))}");
        stored = await StoredParts(s3, bucket, uploadId);
        Ensure(
            stored.Count == 1 && stored.GetValueOrDefault(3) == (DigestB64(chunk), (long)chunk.Length),
            $"ListParts after the matching part holds {StoredRepr(stored)}, expected part 3 with its digest and size");
    }

    private static string DigestB64(byte[] data) => Convert.ToBase64String(XxHash128.Hash(data));

    /// <summary><c>_stored_parts</c>: PartNumber to (ChecksumXXHASH128, Size), every page.</summary>
    private static async Task<Dictionary<int, (string? Checksum, long Size)>> StoredParts(IAmazonS3 s3, string bucket, string uploadId) =>
        (await S3Fidelity.AllParts(s3, bucket, Key, uploadId)).ToDictionary(p => p.PartNumber ?? 0, p => ((string?)p.ChecksumXXHASH128, p.Size ?? 0));

    private static string StoredRepr(Dictionary<int, (string? Checksum, long Size)> parts) =>
        "{" + string.Join(", ", parts.Select(p => $"{p.Key}: ({Py.Repr(p.Value.Checksum)}, {p.Value.Size})")) + "}";
}
