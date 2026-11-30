// Translated from behavioral/s3/check_upload_part_crc32c_parts_combine_into_the_full_object_crc32c.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-crc32c-parts-combine-into-the-full-object-crc32c</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCrc32cPartsCombineIntoTheFullObjectCrc32c
{
    private const string Check = "upload-part-crc32c-parts-combine-into-the-full-object-crc32c";

    /// <summary>
    /// UploadPart with CRC32C stores each part's checksum, which ListParts reports, and a FULL_OBJECT
    /// upload completes with the CRC32C of the whole object's bytes that HeadObject reports again.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-crc32c-parts-combine-into-the-full-object-crc32c")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-c32c-");

        const string key = "archive/frames.dat";
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
            ChecksumType = ChecksumType.FULL_OBJECT,
        });
        var uploadId = started.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        var seen = (started.ChecksumAlgorithm?.Value, started.ChecksumType?.Value);
        Ensure(seen == ("CRC32C", "FULL_OBJECT"), $"CreateMultipartUpload answered {Py.Repr(seen)}");

        // random.Random(CHECK).randbytes(...): any bytes serve; the check only needs them unrelated.
        byte[][] bodies = [S3Fidelity.RandomBytes(5 * 1024 * 1024), S3Fidelity.RandomBytes(5 * 1024 * 1024), S3Fidelity.RandomBytes(777)];
        var sums = bodies.Select(S3Fidelity.Crc32CB64).ToArray();
        var parts = new List<PartETag>();
        for (var i = 0; i < bodies.Length; i++)
        {
            var number = i + 1;
            var output = await s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartNumber = number,
                InputStream = new MemoryStream(bodies[i]),
                ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
                ChecksumCRC32C = sums[i],
            });
            Ensure(output.ChecksumCRC32C == sums[i], $"part {number} ChecksumCRC32C {Py.Repr(output.ChecksumCRC32C)}, expected {Py.Repr(sums[i])}");
            parts.Add(new PartETag { PartNumber = number, ETag = output.ETag, ChecksumCRC32C = sums[i] });
        }

        var listed = (await S3Fidelity.AllParts(s3, bucket, key, uploadId)).ToDictionary(p => p.PartNumber ?? 0, p => (p.ChecksumCRC32C, p.Size ?? 0));
        var want = bodies.Select((b, i) => (Number: i + 1, Value: (sums[i], (long)b.Length))).ToDictionary(e => e.Number, e => e.Value);
        Ensure(
            listed.Count == want.Count && want.All(w => listed.TryGetValue(w.Key, out var l) && l == w.Value),
            $"ListParts (checksum, size) {Py.Repr(listed)}, expected {Py.Repr(want)}");

        // No whole-object value is sent: S3 must derive it from the parts it stored.
        var whole = bodies.SelectMany(b => b).ToArray();
        var expected = S3Fidelity.Crc32CB64(whole);
        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = parts });
        seen = (done.ChecksumCRC32C, done.ChecksumType?.Value);
        Ensure(seen == (expected, "FULL_OBJECT"), $"CompleteMultipartUpload checksum {Py.Repr(seen)}, expected {Py.Repr((expected, "FULL_OBJECT"))}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        var shape = (head.ChecksumCRC32C, head.ChecksumType?.Value, head.ContentLength);
        Ensure(
            shape == (expected, "FULL_OBJECT", whole.Length),
            $"HeadObject (checksum, type, length) {Py.Repr(shape)}, expected {Py.Repr((expected, "FULL_OBJECT", whole.Length))}");
        using var read = await s3.GetObjectAsync(bucket, key);
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual(whole), $"object reads {data.Length} bytes, expected the {whole.Length} uploaded");
    }
}
