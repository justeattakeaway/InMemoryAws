// Translated from behavioral/s3/check_multipart_sha512_part_digests_compose_the_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-sha512-part-digests-compose-the-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartSha512PartDigestsComposeTheObjectChecksum
{
    private const string Check = "multipart-sha512-part-digests-compose-the-object-checksum";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// Each SHA512 part keeps the digest of its bytes, and the completed object's checksum is the
    /// SHA512 of the concatenated part digests: suffixed with the part count on Complete and GetObject,
    /// bare in GetObjectAttributes, which also lists each part's own digest.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-sha512-part-digests-compose-the-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-mp512-");
        const string key = "archive/ledger.bin";
        var first = new byte[5 * Mib];
        for (var i = 0; i < first.Length; i++)
        {
            first[i] = (byte)(i % 256);
        }

        var second = S3Fidelity.RepeatText("closing ledger segment\n", 40);
        byte[][] partsData = [first, second];
        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.SHA512 });
        var uploadId = created.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(created.ChecksumAlgorithm?.Value == "SHA512", $"CreateMultipartUpload reported ChecksumAlgorithm {Py.Repr(created.ChecksumAlgorithm?.Value)}");

        var completed = new List<PartETag>();
        for (var i = 0; i < partsData.Length; i++)
        {
            var number = i + 1;
            var data = partsData[i];
            var part = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(data),
                ChecksumAlgorithm = ChecksumAlgorithm.SHA512,
            });
            var want = B64Sha512(data);
            Ensure(
                part.ChecksumSHA512 == want,
                $"UploadPart {number} returned ChecksumSHA512 {Py.Repr(part.ChecksumSHA512)}, expected {Py.Repr(want)} computed over its {data.Length} bytes");
            completed.Add(new PartETag { PartNumber = number, ETag = part.ETag, ChecksumSHA512 = want });
        }

        var listed = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        Ensure(listed.ChecksumAlgorithm?.Value == "SHA512", $"ListParts reported ChecksumAlgorithm {Py.Repr(listed.ChecksumAlgorithm?.Value)}");
        var seen = (listed.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumSHA512)).ToList();
        var expectedParts = completed.Select(p => (p.PartNumber, p.ChecksumSHA512)).ToList();
        Ensure(seen.SequenceEqual(expectedParts), $"ListParts returned {Py.Repr(seen)}, expected {Py.Repr(expectedParts)}");

        byte[] raw = [.. partsData.SelectMany(SHA512.HashData)];
        var composite = $"{B64Sha512(raw)}-{partsData.Length}";
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = completed });
        Ensure(done.ChecksumSHA512 == composite, $"CompleteMultipartUpload returned ChecksumSHA512 {Py.Repr(done.ChecksumSHA512)}, expected {Py.Repr(composite)}");
        Ensure(done.ChecksumType?.Value == "COMPOSITE", $"CompleteMultipartUpload returned ChecksumType {Py.Repr(done.ChecksumType?.Value)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectParts, ObjectAttributes.ObjectSize],
        });
        // GetObjectAttributes reports the composite digest without the part-count suffix.
        var bare = B64Sha512(raw);
        var checksum = attrs.Checksum;
        var gotAttr = new Dictionary<string, string?>();
        foreach (var (name, value) in new[]
        {
            ("ChecksumCRC32", checksum?.ChecksumCRC32), ("ChecksumCRC32C", checksum?.ChecksumCRC32C),
            ("ChecksumCRC64NVME", checksum?.ChecksumCRC64NVME), ("ChecksumSHA1", checksum?.ChecksumSHA1),
            ("ChecksumSHA256", checksum?.ChecksumSHA256), ("ChecksumSHA512", checksum?.ChecksumSHA512),
            ("ChecksumMD5", checksum?.ChecksumMD5), ("ChecksumType", checksum?.ChecksumType?.Value),
        })
        {
            if (value is not null)
            {
                gotAttr[name] = value;
            }
        }

        var wantAttr = new Dictionary<string, string?> { ["ChecksumSHA512"] = bare, ["ChecksumType"] = "COMPOSITE" };
        Ensure(Py.Equal(gotAttr, wantAttr), $"GetObjectAttributes Checksum was {Py.Repr(gotAttr)}, expected {Py.Repr(wantAttr)}");
        var total = partsData.Sum(d => d.Length);
        Ensure(attrs.ObjectSize == total, $"GetObjectAttributes ObjectSize {Py.Repr(attrs.ObjectSize)}, expected {total}");
        var attrParts = (attrs.ObjectParts?.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumSHA512)).ToList();
        Ensure(attrParts.SequenceEqual(expectedParts), $"GetObjectAttributes ObjectParts were {Py.Repr(attrParts)}, expected {Py.Repr(expectedParts)}");

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        var body = await S3Fidelity.ReadBody(got);
        Ensure(body.AsSpan().SequenceEqual([.. first, .. second]), $"GetObject returned {body.Length} bytes not equal to the {total} uploaded");
        Ensure(got.ChecksumSHA512 == composite, $"GetObject with ChecksumMode returned ChecksumSHA512 {Py.Repr(got.ChecksumSHA512)}, expected {Py.Repr(composite)}");
    }

    private static string B64Sha512(byte[] data) => Convert.ToBase64String(SHA512.HashData(data));
}
