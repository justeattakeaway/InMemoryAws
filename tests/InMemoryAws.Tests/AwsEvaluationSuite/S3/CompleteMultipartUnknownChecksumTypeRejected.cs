// Translated from behavioral/s3/check_complete_multipart_unknown_checksum_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-unknown-checksum-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUnknownChecksumTypeRejected
{
    /// <summary>
    /// CompleteMultipartUpload refuses a ChecksumType outside COMPOSITE and FULL_OBJECT, leaves the
    /// upload open and the key absent, and the same parts then complete as COMPOSITE.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-unknown-checksum-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var body = S3Fidelity.RepeatText("0123456789abcdef", 4096);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpuct-");
        const string key = "assembled/object.bin";
        var upload = await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
            ChecksumType = ChecksumType.COMPOSITE,
        });
        var uploadId = upload.UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));

        var partCrc = S3Fidelity.Crc32B64(body);
        var part = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartNumber = 1,
            InputStream = new MemoryStream(body),
            ChecksumCRC32 = partCrc,
        });
        Ensure(part.ChecksumCRC32 == partCrc, $"UploadPart echoed CRC32 {Py.Repr(part.ChecksumCRC32)}, expected {Py.Repr(partCrc)}");
        List<PartETag> Parts() => [new PartETag { PartNumber = 1, ETag = part.ETag, ChecksumCRC32 = partCrc }];

        var got = await S3Fidelity.ClientError(
            () => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = bucket,
                Key = key,
                UploadId = uploadId,
                PartETags = Parts(),
                ChecksumType = new ChecksumType("PER_PART"),
            }),
            "the call was expected to be refused but returned");
        Ensure(got == ("InvalidRequest", "Value for x-amz-checksum-type header is invalid."), $"ChecksumType PER_PART was refused with {S3Fidelity.Repr(got)}");
        var missing = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but returned");
        Ensure(missing.Code == "404", $"the refused completion left an object behind: HeadObject gave {S3Fidelity.Repr(missing)}");
        var numbers = (await S3Fidelity.ListedParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).ToList();
        Ensure(numbers.SequenceEqual([1]), $"the open upload should still hold part 1, ListParts shows {Py.Repr(numbers)}");

        var done = await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            PartETags = Parts(),
            ChecksumType = ChecksumType.COMPOSITE,
        });
        Ensure(done.ChecksumType == ChecksumType.COMPOSITE, $"the COMPOSITE completion reported ChecksumType {Py.Repr(done.ChecksumType?.Value)}");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ContentLength == body.Length, $"the assembled object is {head.ContentLength} bytes, expected {body.Length}");
        Ensure(head.ChecksumType == ChecksumType.COMPOSITE, $"HeadObject reports ChecksumType {Py.Repr(head.ChecksumType?.Value)}, expected 'COMPOSITE'");
        var read = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(read.AsSpan().SequenceEqual(body), $"GetObject returned {read.Length} bytes that differ from the uploaded part");
    }
}
