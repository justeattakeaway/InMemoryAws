// Translated from behavioral/s3/check_directory_bucket_multipart_crc32_composite_checksum_is_stored_on_the_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-multipart-crc32-composite-checksum-is-stored-on-the-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketMultipartCrc32CompositeChecksumIsStoredOnTheObject
{
    private const string Key = "checksummed.bin";

    /// <summary>Every part but the last must be at least 5 MiB.</summary>
    private const int MinPart = 5 * 1024 * 1024;

    /// <summary>
    /// A CRC32 multipart upload completed on a directory bucket stores the composite checksum,
    /// CRC32 over the part CRC32s with a -2 suffix, and every later checksum-mode read returns it.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-multipart-crc32-composite-checksum-is-stored-on-the-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbcrc-");

        byte[][] chunks = [Fill(5, MinPart), Fill(9, 3001)];
        var uploadId = (await data.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = Key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
        })).UploadId;
        var parts = new List<PartETag>();
        for (var number = 1; number <= chunks.Length; number++)
        {
            var chunk = chunks[number - 1];
            var answer = await data.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(chunk),
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            });
            Ensure(
                answer.ChecksumCRC32 == S3Fidelity.Crc32B64(chunk),
                $"part {number} reported ChecksumCRC32 {Py.Repr(answer.ChecksumCRC32)}, want {Py.Repr(S3Fidelity.Crc32B64(chunk))}");
            parts.Add(new PartETag { PartNumber = number, ETag = answer.ETag, ChecksumCRC32 = answer.ChecksumCRC32 });
        }

        await S3Fidelity.Complete(data, bucket, Key, uploadId, [.. parts]);

        var composite = S3Fidelity.Crc32B64([.. chunks.SelectMany(c => Convert.FromBase64String(S3Fidelity.Crc32B64(c)))]) + $"-{chunks.Length}";
        var head = await data.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumCRC32 == composite, $"HeadObject reported ChecksumCRC32 {Py.Repr(head.ChecksumCRC32)}, want the composite {Py.Repr(composite)}");
        Ensure(head.ChecksumType?.Value == "COMPOSITE", $"HeadObject reported ChecksumType {Py.Repr(head.ChecksumType?.Value)}");

        using var got = await data.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        var body = await S3Fidelity.ReadBody(got);
        Ensure(got.ChecksumCRC32 == composite, $"GetObject reported ChecksumCRC32 {Py.Repr(got.ChecksumCRC32)}, want {Py.Repr(composite)}");
        Ensure(body.AsSpan().SequenceEqual([.. chunks[0], .. chunks[1]]), $"the object holds {body.Length} bytes, want {chunks.Sum(c => c.Length)}");

        var attrs = await data.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectSize],
        });
        var stored = attrs.Checksum?.ChecksumCRC32;
        Ensure(stored == composite, $"GetObjectAttributes reported ChecksumCRC32 {Py.Repr(stored)}, want {Py.Repr(composite)}");
        Ensure(attrs.ObjectSize == body.Length, $"GetObjectAttributes ObjectSize was {Py.Repr(attrs.ObjectSize)}");
    }

    private static byte[] Fill(int seed, int size)
    {
        var block = Enumerable.Range(0, 8192).Select(i => (byte)(((seed * 17) + (i * 3)) % 256)).ToArray();
        var data = new byte[size];
        for (var i = 0; i < size; i++)
        {
            data[i] = block[i % block.Length];
        }

        return data;
    }
}
