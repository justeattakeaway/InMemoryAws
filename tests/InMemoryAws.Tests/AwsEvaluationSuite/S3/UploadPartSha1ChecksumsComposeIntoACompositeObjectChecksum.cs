// Translated from behavioral/s3/check_upload_part_sha1_checksums_compose_into_a_composite_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-sha1-checksums-compose-into-a-composite-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartSha1ChecksumsComposeIntoACompositeObjectChecksum
{
    private const string Check = "upload-part-sha1-checksums-compose-into-a-composite-object-checksum";
    private const string Key = "archive/volume.bin";

    // The first part sits at the 5 MiB minimum for a non-final part; the last part may be smaller.
    private static readonly byte[][] Parts =
    [
        [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 5 * 1024 * 1024 / 256).SelectMany(b => b)],
        S3Fidelity.RepeatText("tail-of-the-volume:", 900),
    ];

    /// <summary>
    /// Each SHA1 part checksum is the digest of that part's bytes, and the completed object's SHA1 is
    /// the composite: the SHA1 of the concatenated part digests suffixed with the part count.
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-sha1-checksums-compose-into-a-composite-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sha1mp-");

        var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.SHA1 });
        var uploadId = upload.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, Key, uploadId));
        Ensure(upload.ChecksumAlgorithm?.Value == "SHA1", $"CreateMultipartUpload reported ChecksumAlgorithm {Py.Repr(upload.ChecksumAlgorithm?.Value)}");

        var digests = Parts.Select(Sha1).ToArray();
        var completed = new List<PartETag>();
        for (var i = 0; i < Parts.Length; i++)
        {
            var number = i + 1;
            var resp = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(Parts[i]),
                ChecksumAlgorithm = ChecksumAlgorithm.SHA1,
            });
            var b64 = Convert.ToBase64String(digests[i]);
            Ensure(resp.ChecksumSHA1 == b64, $"UploadPart {number} returned ChecksumSHA1 {Py.Repr(resp.ChecksumSHA1)}, expected {Py.Repr(b64)}");
            completed.Add(new PartETag { PartNumber = number, ETag = resp.ETag, ChecksumSHA1 = b64 });
        }

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId })).Parts ?? [];
        var seen = listed.Select(p => (p.PartNumber ?? 0, p.ChecksumSHA1, p.Size ?? 0)).ToList();
        var want = Parts.Select((p, i) => (i + 1, Convert.ToBase64String(digests[i]), (long)p.Length)).ToList();
        Ensure(seen.SequenceEqual(want), $"ListParts reported {Py.Repr(seen)}, expected {Py.Repr(want)}");

        var composite = $"{Convert.ToBase64String(Sha1(digests.SelectMany(d => d).ToArray()))}-{Parts.Length}";
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = Key, UploadId = uploadId, PartETags = completed });
        Ensure(done.ChecksumSHA1 == composite, $"CompleteMultipartUpload returned ChecksumSHA1 {Py.Repr(done.ChecksumSHA1)}, expected {Py.Repr(composite)}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA1 == composite, $"HeadObject returned ChecksumSHA1 {Py.Repr(head.ChecksumSHA1)}, expected {Py.Repr(composite)}");
        Ensure(head.ChecksumType?.Value == "COMPOSITE", $"HeadObject ChecksumType {Py.Repr(head.ChecksumType?.Value)}, expected 'COMPOSITE'");
        var total = Parts.Sum(p => p.Length);
        Ensure(head.ContentLength == total, $"HeadObject ContentLength {Py.Repr(head.ContentLength)}, expected {Py.Repr(total)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectParts],
        });
        var objectParts = attrs.ObjectParts;
        Ensure(objectParts?.TotalPartsCount == Parts.Length, $"GetObjectAttributes TotalPartsCount {Py.Repr(objectParts?.TotalPartsCount)}, expected {Parts.Length}");
        var perPart = (objectParts?.Parts ?? []).Select(p => (p.PartNumber ?? 0, p.ChecksumSHA1)).ToList();
        Ensure(
            perPart.SequenceEqual(digests.Select((d, i) => (i + 1, Convert.ToBase64String(d)))),
            $"GetObjectAttributes part checksums were {Py.Repr(perPart)}");

        // The object-level attribute omits the "-<parts>" suffix that HeadObject carries.
        var whole = attrs.Checksum?.ChecksumSHA1;
        Ensure(whole == composite.Split('-')[0], $"GetObjectAttributes Checksum was {Py.Repr(whole)}, expected ChecksumSHA1 {Py.Repr(composite.Split('-')[0])}");

        using var second = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var body = await S3Fidelity.ReadBody(second);
        Ensure(body.AsSpan().SequenceEqual(Parts[1]), $"GetObject PartNumber=2 returned {body.Length} bytes not equal to part 2");
        Ensure(
            second.ChecksumSHA1 == Convert.ToBase64String(digests[1]),
            $"GetObject PartNumber=2 returned ChecksumSHA1 {Py.Repr(second.ChecksumSHA1)}, expected {Py.Repr(Convert.ToBase64String(digests[1]))}");
    }

    private static byte[] Sha1(byte[] data)
    {
#pragma warning disable CA5350 // S3 offers SHA-1 checksums.
        return SHA1.HashData(data);
#pragma warning restore CA5350
    }
}
