// Translated from behavioral/s3/check_sha512_completion_with_a_composite_of_misordered_part_digests_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.sha512-completion-with-a-composite-of-misordered-part-digests-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class Sha512CompletionWithACompositeOfMisorderedPartDigestsRejected
{
    private const string Check = "sha512-completion-with-a-composite-of-misordered-part-digests-rejected";
    private const int PartOne = 5 * 1024 * 1024;
    private const int PartTwo = 9_973;

    /// <summary>
    /// A SHA512 upload completed with a whole-object SHA-512 built from its part digests in reverse
    /// order is refused with 400 BadDigest and creates nothing; the in-order composite completes it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.sha512-completion-with-a-composite-of-misordered-part-digests-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s512ord-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "bundles/release.tar";
        var upload = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.SHA512 })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, upload));
        Ensure(
            upload is not null && Encoding.UTF8.GetByteCount(upload) is > 0 and <= 1024,
            $"the SHA512 upload's UploadId has length {upload?.Length}, expected a 1-1024 byte string");

        byte[][] bodies = [Chunk("release-a", PartOne), Chunk("release-b", PartTwo)];
        var parts = new List<PartETag>();
        var raw = new List<byte[]>();
        for (var number = 1; number <= bodies.Length; number++)
        {
            var body = bodies[number - 1];
            var d = SHA512.HashData(body);
            var sent = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = upload,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ChecksumSHA512 = Convert.ToBase64String(d),
            });
            Ensure(sent.ChecksumSHA512 == Convert.ToBase64String(d), $"UploadPart {number} echoed ChecksumSHA512 {Py.Repr(sent.ChecksumSHA512)}");
            Ensure(
                S3CopiedRanges.IsPartETag(sent.ETag),
                $"UploadPart {number} answered ETag {Py.Repr(sent.ETag)}, expected a double-quoted 32-character lowercase hex string");
            parts.Add(new PartETag { PartNumber = number, ETag = sent.ETag, ChecksumSHA512 = Convert.ToBase64String(d) });
            raw.Add(d);
        }

        var inOrder = $"{Convert.ToBase64String(SHA512.HashData([.. raw[0], .. raw[1]]))}-2";
        var reversedOrder = $"{Convert.ToBase64String(SHA512.HashData([.. raw[1], .. raw[0]]))}-2";
        Ensure(inOrder != reversedOrder, "the two composites coincide");

        // Break exactly one thing: the whole-object value hashes the part digests in reverse order.
        var got = await S3Fidelity.RefusalWithStatus(() => Complete(reversedOrder), "the completion with a misordered composite was accepted");
        var want = ("BadDigest", "The sha512 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"the misordered composite drew {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        Ensure(await S3Fidelity.HeadObjectHttpStatus(s3, bucket, key) == 404, "the refused completion left an object at the key");
        var numbers = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = upload })).Parts?.Select(p => p.PartNumber).ToList();
        Ensure(numbers is [1, 2], $"after the refusal ListParts shows parts {Py.Repr(numbers)}");

        // Positive control: the in-order composite completes the same upload.
        var done = await Complete(inOrder);
        Ensure(
            (done.ChecksumSHA512, done.ChecksumType?.Value) == (inOrder, "COMPOSITE"),
            $"the completion returned ({Py.Repr(done.ChecksumSHA512)}, {Py.Repr(done.ChecksumType?.Value)}), expected ({Py.Repr(inOrder)}, 'COMPOSITE')");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(
            data.AsSpan().SequenceEqual([.. bodies[0], .. bodies[1]]),
            $"the completed object is {data.Length} bytes, expected {bodies[0].Length + bodies[1].Length}");

        Task<CompleteMultipartUploadResponse> Complete(string checksum) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = upload,
            PartETags = parts,
            ChecksumSHA512 = checksum,
        });
    }

    private static byte[] Chunk(string label, int size) => S3CopiedRanges.Blocks(size, i => SHA256.HashData(Encoding.UTF8.GetBytes($"{label}#{i}")));
}
