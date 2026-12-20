// Translated from behavioral/s3/check_upload_part_wrong_crc64nvme_rejected_and_list_parts_reports_the_true_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-wrong-crc64nvme-rejected-and-list-parts-reports-the-true-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartWrongCrc64nvmeRejectedAndListPartsReportsTheTrueOne
{
    private const string Check = "upload-part-wrong-crc64nvme-rejected-and-list-parts-reports-the-true-one";
    private const string Key = "ledger/segment-0001.bin";

    // One part of deterministic bytes; a lone part may be any size.
    private static byte[] Segment => [.. Enumerable.Range(0, 196_608).Select(i => (byte)((i * 31 + 7) % 251))];

    /// <summary>
    /// UploadPart refuses a CRC64NVME that is not of the part's bytes and stores no part; the true
    /// CRC64NVME is kept, ListParts reports it, and the completed object serves it as its checksum.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-wrong-crc64nvme-rejected-and-list-parts-reports-the-true-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-crc64part-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var segment = Segment;
        var started = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = Key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC64NVME,
            ChecksumType = ChecksumType.FULL_OBJECT,
        });
        var uploadId = started.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, Key, uploadId));
        var opened = (started.ChecksumAlgorithm?.Value, started.ChecksumType?.Value);
        Ensure(opened == ("CRC64NVME", "FULL_OBJECT"), $"CreateMultipartUpload answered {Py.Repr(opened)}");

        var trueSum = S3Fidelity.Crc64NvmeB64(segment);
        var otherSum = S3Fidelity.Crc64NvmeB64(segment[..^1]);
        Ensure(otherSum != trueSum, "the two CRC64NVME values must differ for the refusal to mean anything");

        Task<UploadPartResponse> Put(string sum) => s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(segment),
            ChecksumAlgorithm = ChecksumAlgorithm.CRC64NVME,
            ChecksumCRC64NVME = sum,
        });

        var refused = await S3Fidelity.BotoError(() => Put(otherSum), "the call was expected to be refused but succeeded");
        Ensure(
            (refused.Code, refused.Message) == ("BadDigest", "The CRC64NVME you specified did not match the calculated checksum."),
            $"a part sent with the CRC64NVME of one byte fewer gave {Py.Repr((refused.Code, refused.Message))}");
        Ensure(refused.Status == 400, $"the BadDigest refusal came back with HTTP {refused.Status}, expected 400");
        var empty = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId });
        Ensure((empty.Parts ?? []).Count == 0, $"the refused part left {Py.Repr((empty.Parts ?? []).Select(p => p.PartNumber).ToList())} in ListParts");

        var stored = await Put(trueSum);
        Ensure(stored.ChecksumCRC64NVME == trueSum, $"UploadPart echoed ChecksumCRC64NVME {Py.Repr(stored.ChecksumCRC64NVME)}, sent {Py.Repr(trueSum)}");
        var listing = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId });
        var parts = (listing.Parts ?? []).Select(p => (p.PartNumber ?? 0, (string?)p.ChecksumCRC64NVME, p.Size ?? 0)).ToList();
        Ensure(
            parts.SequenceEqual([(1, trueSum, (long)segment.Length)]),
            $"ListParts reported {Py.Repr(parts)}, expected part 1 with {Py.Repr(trueSum)} and {segment.Length} bytes");
        var header = (listing.ChecksumAlgorithm?.Value, listing.ChecksumType?.Value);
        Ensure(header == ("CRC64NVME", "FULL_OBJECT"), $"ListParts described the upload as {Py.Repr(header)}");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = Key,
            UploadId = uploadId,
            ChecksumType = ChecksumType.FULL_OBJECT,
            ChecksumCRC64NVME = trueSum,
            PartETags = [new PartETag { PartNumber = 1, ETag = stored.ETag, ChecksumCRC64NVME = trueSum }],
        });
        var closed = (done.ChecksumCRC64NVME, done.ChecksumType?.Value);
        Ensure(closed == (trueSum, "FULL_OBJECT"), $"CompleteMultipartUpload answered {Py.Repr(closed)}, expected {Py.Repr((trueSum, "FULL_OBJECT"))}");

        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        var data = await S3Fidelity.ReadBody(got);
        Ensure(data.SequenceEqual(segment), $"the object reads {data.Length} bytes, not the {segment.Length} uploaded");
        var served = (got.ChecksumCRC64NVME, got.ChecksumType?.Value);
        Ensure(
            served == (S3Fidelity.Crc64NvmeB64(data), "FULL_OBJECT"),
            $"GetObject served checksum {Py.Repr(served)} for bytes whose CRC64NVME is {Py.Repr(S3Fidelity.Crc64NvmeB64(data))}");
    }
}
