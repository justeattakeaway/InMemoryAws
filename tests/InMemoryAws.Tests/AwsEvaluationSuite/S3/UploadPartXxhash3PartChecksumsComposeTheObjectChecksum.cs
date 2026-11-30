// Translated from behavioral/s3/check_upload_part_xxhash3_part_checksums_compose_the_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.IO.Hashing;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-xxhash3-part-checksums-compose-the-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartXxhash3PartChecksumsComposeTheObjectChecksum
{
    private const string Check = "upload-part-xxhash3-part-checksums-compose-the-object-checksum";
    private const int Mib = 1024 * 1024;

    /// <summary>
    /// UploadPart with ChecksumAlgorithm XXHASH3 stores each part's XXH3-64 and lists it; the
    /// completed object's checksum is the XXH3-64 of the joined part digests, plus the part count.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-xxhash3-part-checksums-compose-the-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpxxh3-");

        const string key = "exports/ledger-2.bin";
        byte[][] parts =
        [
            [.. Enumerable.Repeat(Enumerable.Range(0, 251).Select(i => (byte)i), (5 * Mib / 251) + 1).SelectMany(b => b).Take(5 * Mib)],
            [.. "closing-batch:"u8, .. S3Fidelity.Repeat('z', 4096)],
        ];
        var rawDigests = parts.Select(p => XxHash3.Hash(p)).ToArray();

        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.XXHASH3 });
        var uploadId = created.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        Ensure(created.ChecksumAlgorithm?.Value == "XXHASH3", $"CreateMultipartUpload answered ChecksumAlgorithm={Py.Repr(created.ChecksumAlgorithm?.Value)}");
        Ensure(created.ChecksumType?.Value == "COMPOSITE", $"an XXHASH3 upload answered ChecksumType={Py.Repr(created.ChecksumType?.Value)}, want 'COMPOSITE'");

        var completedParts = new List<PartETag>();
        for (var i = 0; i < parts.Length; i++)
        {
            var number = i + 1;
            var resp = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(parts[i]),
                ChecksumAlgorithm = ChecksumAlgorithm.XXHASH3,

                // botocore computes XXH3 itself (awscrt); the .NET SDK sends it only when given.
                ChecksumXXHASH3 = B64(rawDigests[i]),
            });
            Ensure(
                resp.ChecksumXXHASH3 == B64(rawDigests[i]),
                $"UploadPart {number} returned ChecksumXXHASH3={Py.Repr(resp.ChecksumXXHASH3)}; the XXH3-64 of its {parts[i].Length} bytes is {Py.Repr(B64(rawDigests[i]))}");
            completedParts.Add(new PartETag { PartNumber = number, ETag = resp.ETag, ChecksumXXHASH3 = resp.ChecksumXXHASH3 });
        }

        var listed = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId });
        Ensure(listed.ChecksumAlgorithm?.Value == "XXHASH3", $"ListParts names ChecksumAlgorithm={Py.Repr(listed.ChecksumAlgorithm?.Value)}");
        var stored = (listed.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.ChecksumXXHASH3, p.Size ?? 0)).ToList();
        var want = parts.Select((b, i) => (i + 1, B64(rawDigests[i]), (long)b.Length)).ToList();
        Ensure(stored.SequenceEqual(want), $"ListParts returned {Py.Repr(stored)}, want {Py.Repr(want)}");

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = completedParts });

        var composite = $"{B64(XxHash3.Hash(rawDigests.SelectMany(d => d).ToArray()))}-{parts.Length}";
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            head.ChecksumXXHASH3 == composite,
            $"HeadObject returned ChecksumXXHASH3={Py.Repr(head.ChecksumXXHASH3)}; the XXH3-64 of the concatenated part digests is {Py.Repr(composite)}");
        Ensure(head.ChecksumType?.Value == "COMPOSITE", $"HeadObject returned ChecksumType={Py.Repr(head.ChecksumType?.Value)}, want 'COMPOSITE'");
        var total = parts.Sum(p => p.Length);
        Ensure(head.ContentLength == total, $"the object is {head.ContentLength} bytes, want {total}");

        var second = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            second.ChecksumXXHASH3 == B64(rawDigests[1]),
            $"HeadObject of part 2 returned ChecksumXXHASH3={Py.Repr(second.ChecksumXXHASH3)}, want that part's own {Py.Repr(B64(rawDigests[1]))}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectParts],
        });
        var perPart = (attrs.ObjectParts?.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.ChecksumXXHASH3)).ToList();
        Ensure(
            perPart.SequenceEqual(rawDigests.Select((r, i) => (i + 1, B64(r)))),
            $"GetObjectAttributes listed part checksums {Py.Repr(perPart)}");
        var bare = composite[..composite.LastIndexOf('-')];
        Ensure(
            attrs.Checksum?.ChecksumXXHASH3 == bare,
            $"GetObjectAttributes returned Checksum {Py.Repr(attrs.Checksum?.ChecksumXXHASH3)}, want the composite digest {Py.Repr(bare)}");
    }

    private static string B64(byte[] raw) => Convert.ToBase64String(raw);
}
