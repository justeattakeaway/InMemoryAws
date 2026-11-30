// Translated from behavioral/s3/check_upload_part_with_a_wrong_xxhash64_is_rejected_and_the_right_one_is_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.IO.Hashing;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-with-a-wrong-xxhash64-is-rejected-and-the-right-one-is-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWithAWrongXxhash64IsRejectedAndTheRightOneIsStored
{
    private const string Check = "upload-part-with-a-wrong-xxhash64-is-rejected-and-the-right-one-is-stored";

    /// <summary>
    /// UploadPart refuses an XXHASH64 that does not match the part's bytes and stores no part, then
    /// stores the matching value, which ListParts, the composite object checksum and HeadObject report.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-with-a-wrong-xxhash64-is-rejected-and-the-right-one-is-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-xxh-");

        const string key = "ledger/segment.bin";
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH64 });
        var uploadId = started.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        Ensure(started.ChecksumAlgorithm?.Value == "XXHASH64", $"CreateMultipartUpload ChecksumAlgorithm {Py.Repr(started.ChecksumAlgorithm?.Value)}, expected 'XXHASH64'");

        // random.Random(CHECK).randbytes(...): any bytes serve; the check only needs them unrelated.
        var first = S3Fidelity.RandomBytes(5 * 1024 * 1024);
        var second = S3Fidelity.RandomBytes(1531);
        var (d1, d2) = (XxHash64.Hash(first), XxHash64.Hash(second));

        Task<UploadPartResponse> Put(int number, byte[] body, string checksum) => s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = number,
            InputStream = new MemoryStream(body),
            ChecksumAlgorithm = ChecksumAlgorithm.XXHASH64,
            ChecksumXXHASH64 = checksum,
        });

        var one = await Put(1, first, B64(d1));
        Ensure(one.ChecksumXXHASH64 == B64(d1), $"part 1 ChecksumXXHASH64 {Py.Repr(one.ChecksumXXHASH64)}, expected {Py.Repr(B64(d1))}");

        // Part 1's well-formed digest sent with part 2's bytes: only the value is wrong.
        var refused = await S3Fidelity.BotoError(() => Put(2, second, B64(d1)), "S3 accepted a part whose XXHASH64 does not match its bytes");
        var got = (refused.Code, refused.Message, refused.Status);
        var want = ("BadDigest", "The XXHASH64 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"UploadPart with a mismatched XXHASH64: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var listed = await Listed(s3, bucket, key, uploadId);
        Ensure(
            listed.Count == 1 && listed.GetValueOrDefault(1) == B64(d1),
            $"after the refusal ListParts holds {Py.Repr(listed)}, expected only part 1");

        var two = await Put(2, second, B64(d2));
        Ensure(two.ChecksumXXHASH64 == B64(d2), $"part 2 ChecksumXXHASH64 {Py.Repr(two.ChecksumXXHASH64)}, expected {Py.Repr(B64(d2))}");
        listed = await Listed(s3, bucket, key, uploadId);
        Ensure(
            listed.Count == 2 && listed.GetValueOrDefault(1) == B64(d1) && listed.GetValueOrDefault(2) == B64(d2),
            $"ListParts checksums {Py.Repr(listed)}, expected both parts");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags =
            [
                new PartETag { PartNumber = 1, ETag = one.ETag, ChecksumXXHASH64 = B64(d1) },
                new PartETag { PartNumber = 2, ETag = two.ETag, ChecksumXXHASH64 = B64(d2) },
            ],
        });
        var composite = $"{B64(XxHash64.Hash([.. d1, .. d2]))}-2";
        var seen = (done.ChecksumXXHASH64, done.ChecksumType?.Value);
        Ensure(seen == (composite, "COMPOSITE"), $"CompleteMultipartUpload checksum {Py.Repr(seen)}, expected {Py.Repr((composite, "COMPOSITE"))}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var shape = (head.ChecksumXXHASH64, head.PartsCount, head.ContentLength);
        Ensure(
            shape == (B64(d2), 2, second.Length),
            $"HeadObject part 2 (checksum, parts, length) {Py.Repr(shape)}, expected {Py.Repr((B64(d2), 2, second.Length))}");
        using var read = await s3.GetObjectAsync(bucket, key);
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual([.. first, .. second]), $"object reads {data.Length} bytes, expected the {first.Length + second.Length} uploaded");
    }

    private static string B64(byte[] raw) => Convert.ToBase64String(raw);

    /// <summary><c>_listed</c>: PartNumber -> ChecksumXXHASH64, every page.</summary>
    private static async Task<Dictionary<int, string?>> Listed(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        (await S3Fidelity.AllParts(s3, bucket, key, uploadId)).ToDictionary(p => p.PartNumber ?? 0, p => (string?)p.ChecksumXXHASH64);
}
