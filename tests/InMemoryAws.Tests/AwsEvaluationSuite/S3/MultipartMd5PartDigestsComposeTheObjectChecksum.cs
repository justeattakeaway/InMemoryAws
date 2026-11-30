// Translated from behavioral/s3/check_multipart_md5_part_digests_compose_the_object_checksum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-md5-part-digests-compose-the-object-checksum</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartMd5PartDigestsComposeTheObjectChecksum
{
    /// <summary>
    /// A multipart upload created with the MD5 algorithm is COMPOSITE: each part keeps its own MD5,
    /// and the object's checksum is the MD5 of the concatenated part digests suffixed with the part count.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-md5-part-digests-compose-the-object-checksum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // Every part but the last must be at least 5 MiB.
        var partOne = S3Fidelity.RepeatText("0123456789abcdef", 65536 * 5);
        var partTwo = S3Fidelity.RepeatText("closing segment of the archive\n", 64);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-md5mpu-");
        const string key = "archive/bundle.bin";
        var created = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key, ChecksumAlgorithm = ChecksumAlgorithm.MD5 });
        var uploadId = created.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            (created.ChecksumAlgorithm?.Value, created.ChecksumType?.Value) == ("MD5", "COMPOSITE"),
            $"CreateMultipartUpload answered algorithm {Py.Repr(created.ChecksumAlgorithm?.Value)} and type {Py.Repr(created.ChecksumType?.Value)}, expected 'MD5' and the default 'COMPOSITE'");

        byte[][] datas = [partOne, partTwo];
        var digests = datas.Select(S3Fidelity.Md5).ToArray();
        var parts = new List<PartETag>();
        for (var i = 0; i < datas.Length; i++)
        {
            var number = i + 1;
            var b64 = Convert.ToBase64String(digests[i]);
            var up = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(datas[i]),
                ChecksumMD5 = b64,
            });
            Ensure(up.ChecksumMD5 == b64, $"UploadPart {number} answered ChecksumMD5 {Py.Repr(up.ChecksumMD5)}, expected {Py.Repr(b64)}");
            parts.Add(new PartETag { PartNumber = number, ETag = up.ETag, ChecksumMD5 = b64 });
        }

        var listed = ((await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId })).Parts ?? [])
            .Select(p => (p.PartNumber, p.ChecksumMD5)).ToList();
        Ensure(
            listed.SequenceEqual([((int?)1, Convert.ToBase64String(digests[0])), (2, Convert.ToBase64String(digests[1]))]),
            $"ListParts reported {Py.Repr(listed)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts });

        var composite = S3Fidelity.Md5([.. digests[0], .. digests[1]]);
        var want = $"{Convert.ToBase64String(composite)}-2";
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            (head.ChecksumMD5, head.ChecksumType?.Value) == (want, "COMPOSITE"),
            $"HeadObject reported ChecksumMD5 {Py.Repr(head.ChecksumMD5)} and type {Py.Repr(head.ChecksumType?.Value)}, expected {Py.Repr(want)} and 'COMPOSITE'");
        Ensure(
            head.ETag.Trim('"') == $"{Convert.ToHexStringLower(composite)}-2",
            $"the multipart ETag {Py.Repr(head.ETag)} is not the hex form of the composite digest {Py.Repr(Convert.ToHexStringLower(composite))}-2");
        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.ObjectParts, ObjectAttributes.ObjectSize],
        });
        var seen = (attrs.ObjectParts?.Parts ?? []).Select(p => (p.PartNumber, p.ChecksumMD5, p.Size)).ToList();
        Ensure(
            seen.SequenceEqual([((int?)1, Convert.ToBase64String(digests[0]), (long?)partOne.Length), (2, Convert.ToBase64String(digests[1]), partTwo.Length)]),
            $"GetObjectAttributes ObjectParts were {Py.Repr(seen)}");
        Ensure(attrs.ObjectSize == partOne.Length + partTwo.Length, $"ObjectSize {Py.Repr(attrs.ObjectSize)}, expected {partOne.Length + partTwo.Length}");

        using var tail = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, PartNumber = 2, ChecksumMode = ChecksumMode.ENABLED });
        var tailBody = await S3Fidelity.ReadBody(tail);
        Ensure(
            tailBody.AsSpan().SequenceEqual(partTwo) && tail.ChecksumMD5 == Convert.ToBase64String(digests[1]),
            $"GetObject PartNumber=2 returned {tailBody.Length} bytes with ChecksumMD5 {Py.Repr(tail.ChecksumMD5)}, expected the second part and its own digest {Py.Repr(Convert.ToBase64String(digests[1]))}");
    }
}
