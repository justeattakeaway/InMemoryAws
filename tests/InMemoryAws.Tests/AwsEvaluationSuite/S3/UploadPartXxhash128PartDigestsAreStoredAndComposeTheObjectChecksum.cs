// Translated from behavioral/s3/check_upload_part_xxhash128_part_digests_are_stored_and_compose_the_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-xxhash128-part-digests-are-stored-and-compose-the-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartXxhash128PartDigestsAreStoredAndComposeTheObjectChecksum
{
    private const string Check = "upload-part-xxhash128-part-digests-are-stored-and-compose-the-object-checksum";
    private const string Key = "exports/batch-0001.bin";

    /// <summary>
    /// UploadPart under an XXHASH128 multipart upload returns and stores each part's XXH3-128 digest,
    /// which ListParts and GetObjectAttributes report and which compose the object's composite checksum.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/mpuoverview.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-xxhash128-part-digests-are-stored-and-compose-the-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-mx128-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var mpu = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128 });
        var uploadId = mpu.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, Key, uploadId));
        Ensure(mpu.ChecksumAlgorithm == ChecksumAlgorithm.XXHASH128, $"CreateMultipartUpload reports ChecksumAlgorithm {Py.Repr(mpu.ChecksumAlgorithm?.Value)}, expected 'XXHASH128'");

        var bodies = new SortedDictionary<int, byte[]> { [1] = Payload("head", 5 * 1024 * 1024), [2] = Payload("tail", 2049) };
        var digests = bodies.ToDictionary(b => b.Key, b => XxHash128.Hash(b.Value));
        var etags = new Dictionary<int, string>();
        foreach (var (number, body) in bodies)
        {
            var output = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(body),
                ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128,
                // botocore computes the part's XXH3-128 with awscrt; the .NET SDK computes no XXHASH
                // digest, so the port sends the same header value itself.
                ChecksumXXHASH128 = B64(digests[number]),
            });
            etags[number] = output.ETag;
            Ensure(
                output.ChecksumXXHASH128 == B64(digests[number]),
                $"UploadPart {number} returned ChecksumXXHASH128 {Py.Repr(output.ChecksumXXHASH128)}, expected {Py.Repr(B64(digests[number]))}");
        }

        var listed = (await S3Fidelity.AllParts(s3, bucket, Key, uploadId)).ToDictionary(p => p.PartNumber ?? 0, p => (string?)p.ChecksumXXHASH128);
        var wantListed = digests.ToDictionary(d => d.Key, d => (string?)B64(d.Value));
        Ensure(SameDigests(listed, wantListed), $"ListParts digests {DigestsRepr(listed)}, expected {DigestsRepr(wantListed)}");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            PartETags = [.. new[] { 1, 2 }.Select(n => new PartETag { PartNumber = n, ETag = etags[n], ChecksumXXHASH128 = B64(digests[n]) })],
        });
        var composite = $"{B64(XxHash128.Hash([.. digests[1], .. digests[2]]))}-2";
        var got = (done.ChecksumXXHASH128, done.ChecksumType?.Value);
        Ensure(got == (composite, "COMPOSITE"), $"CompleteMultipartUpload checksum ({Py.Repr(got.ChecksumXXHASH128)}, {Py.Repr(got.Value)}), expected ({Py.Repr(composite)}, 'COMPOSITE')");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectParts, ObjectAttributes.ObjectSize],
        });
        var parts = (attrs.ObjectParts?.Parts ?? []).ToDictionary(p => p.PartNumber ?? 0, p => (string?)p.ChecksumXXHASH128);
        var summary = (attrs.Checksum?.ChecksumXXHASH128, attrs.ObjectParts?.TotalPartsCount, parts, attrs.ObjectSize);
        var want = (composite.Split('-')[0], 2, wantListed, (long)(bodies[1].Length + bodies[2].Length));
        Ensure(
            summary.ChecksumXXHASH128 == want.Item1 && summary.TotalPartsCount == want.Item2 && SameDigests(summary.parts, want.wantListed) && summary.ObjectSize == want.Item4,
            $"GetObjectAttributes (checksum, parts, part digests, size) ({Py.Repr(summary.ChecksumXXHASH128)}, {Py.Repr(summary.TotalPartsCount)}, {DigestsRepr(summary.parts)}, {Py.Repr(summary.ObjectSize)}), "
            + $"expected ({Py.Repr(want.Item1)}, {want.Item2}, {DigestsRepr(want.wantListed)}, {want.Item4})");

        var data = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(data.SequenceEqual([.. bodies[1], .. bodies[2]]), $"the object reads back {data.Length} bytes that differ from the parts");
    }

    private static string B64(byte[] raw) => Convert.ToBase64String(raw);

    /// <summary><c>_payload(label, size)</c>: <paramref name="size"/> deterministic bytes derived from <paramref name="label"/>.</summary>
    private static byte[] Payload(string label, int size)
    {
        var output = new List<byte>(size + 32);
        for (var counter = 0; output.Count < size; counter++)
        {
            output.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes($"{label}:{counter}")));
        }

        return [.. output.Take(size)];
    }

    private static bool SameDigests(Dictionary<int, string?> a, Dictionary<int, string?> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    private static string DigestsRepr(Dictionary<int, string?> digests) =>
        "{" + string.Join(", ", digests.OrderBy(p => p.Key).Select(p => $"{p.Key}: {Py.Repr(p.Value)}")) + "}";
}
