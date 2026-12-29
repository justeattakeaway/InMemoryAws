// Translated from behavioral/s3/check_get_object_part_number_of_a_noncurrent_multipart_version_serves_its_part.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-part-number-of-a-noncurrent-multipart-version-serves-its-part</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectPartNumberOfANoncurrentMultipartVersionServesItsPart
{
    private const string Check = "get-object-part-number-of-a-noncurrent-multipart-version-serves-its-part";
    private const string Key = "archive/telemetry-batch.bin";

    /// <summary>The smallest size a part other than the last may have.</summary>
    private const int Lead = 5 * 1024 * 1024;

    /// <summary>
    /// GetObject with VersionId and PartNumber serves each part of a noncurrent multipart version,
    /// with its Content-Range, PartsCount and part CRC32C, while the single-part current one refuses part 2.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-part-number-of-a-noncurrent-multipart-version-serves-its-part")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3VersionedUploads.NewBucket(ctx, "sim2real-behav-pnver-", Check);

        var lead = new byte[Lead];
        for (var i = 0; i < Lead; i++)
        {
            lead[i] = "0123456789abcdef"u8[i % 16];
        }

        var tail = "closing frame: sensors 1-48 reported, 0 gaps\n"u8.ToArray();
        byte[][] bodies = [lead, tail];
        var uploadId = S3VersionedUploads.OpaqueId(
            (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key, ChecksumAlgorithm = ChecksumAlgorithm.CRC32C })).UploadId,
            "CreateMultipartUpload UploadId");
        var parts = new List<PartETag>();
        for (var number = 1; number <= bodies.Length; number++)
        {
            var sent = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = Key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(bodies[number - 1]),
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
            });
            parts.Add(new PartETag { PartNumber = number, ETag = sent.ETag, ChecksumCRC32C = sent.ChecksumCRC32C });
        }

        for (var index = 0; index < bodies.Length; index++)
        {
            var expected = S3Fidelity.Crc32CB64(bodies[index]);
            Ensure(
                parts[index].ChecksumCRC32C == expected,
                $"UploadPart {index + 1} reported ChecksumCRC32C {Py.Repr(parts[index].ChecksumCRC32C)}, expected {Py.Repr(expected)}");
        }

        var built = S3VersionedUploads.OpaqueId((await S3Fidelity.Complete(s3, bucket, Key, uploadId, [.. parts])).VersionId, "the completed upload's VersionId");

        var newer = S3VersionedUploads.OpaqueId(
            (await S3BucketCompare.Put(s3, bucket, Key, "superseding single-part body\n"u8.ToArray())).VersionId, "the overwrite's VersionId");
        Ensure(newer != built, "the overwrite reported the same VersionId as the upload");

        var total = Lead + tail.Length;
        Task<GetObjectResponse> ReadPart(int number) => S3Fidelity.GetObject(s3, bucket, Key, r =>
        {
            r.VersionId = built;
            r.PartNumber = number;
            r.ChecksumMode = ChecksumMode.ENABLED;
        });
        using (var first = await ReadPart(1))
        {
            Ensure((await S3Fidelity.ReadBody(first)).SequenceEqual(lead), "part 1 of the noncurrent version read back other bytes");
            Ensure(first.VersionId == built, "the part 1 read named another version than the upload built");
            Ensure(first.PartsCount == 2, $"the part 1 read reported PartsCount {Py.Repr(first.PartsCount)}");
            Ensure(first.ContentRange == $"bytes 0-{Lead - 1}/{total}", $"part 1 came with ContentRange {Py.Repr(first.ContentRange)}");
            var expected = S3Fidelity.Crc32CB64(lead);
            Ensure(first.ChecksumCRC32C == expected, $"part 1 came with ChecksumCRC32C {Py.Repr(first.ChecksumCRC32C)}, expected {Py.Repr(expected)}");
        }

        using (var got = await ReadPart(2))
        {
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(tail), "part 2 of the noncurrent version read back other bytes");
            Ensure(got.VersionId == built, "the part 2 read named another version than the upload built");
            Ensure(got.PartsCount == 2, $"the part read reported PartsCount {Py.Repr(got.PartsCount)}");
            Ensure(got.ContentRange == $"bytes {Lead}-{total - 1}/{total}", $"part 2 came with ContentRange {Py.Repr(got.ContentRange)}");
            var expected = S3Fidelity.Crc32CB64(tail);
            Ensure(got.ChecksumCRC32C == expected, $"part 2 came with ChecksumCRC32C {Py.Repr(got.ChecksumCRC32C)}, expected {Py.Repr(expected)}");
        }

        var (code, message, status) = await S3Fidelity.RefusalWithStatus(
            () => S3Fidelity.GetObject(s3, bucket, Key, r => r.PartNumber = 2), "expected a refusal, got an answer");
        Ensure((status, code) == (416, "InvalidPartNumber"), $"PartNumber 2 of the single-part current version answered {status} {Py.Repr(code)}");
        Ensure(message == "The requested partnumber is not satisfiable", $"the refusal message was {Py.Repr(message)}");
    }
}
