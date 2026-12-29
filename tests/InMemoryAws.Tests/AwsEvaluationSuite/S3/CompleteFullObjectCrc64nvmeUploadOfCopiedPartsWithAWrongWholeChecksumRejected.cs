// Translated from behavioral/s3/check_complete_full_object_crc64nvme_upload_of_copied_parts_with_a_wrong_whole_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-full-object-crc64nvme-upload-of-copied-parts-with-a-wrong-whole-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteFullObjectCrc64nvmeUploadOfCopiedPartsWithAWrongWholeChecksumRejected
{


    /// <summary>
    /// A full-object CRC64NVME upload assembled by UploadPartCopy refuses a completion whose
    /// whole-object checksum is not the CRC-64/NVME of the copied bytes, and lands no object; the true one completes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-full-object-crc64nvme-upload-of-copied-parts-with-a-wrong-whole-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-fobad-");
        await S3Fidelity.TagBucket(s3, bucket, "full-object-digest");

        var payload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 4000).Select(i => $"event={i};kind={"abc"[i % 3]}\n")));
        await S3BucketCompare.Put(s3, bucket, "journal/events.log", payload);
        var split = payload.Length / 3;

        const string key = "journal/events-copy.log";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ChecksumAlgorithm = ChecksumAlgorithm.CRC64NVME,
            ChecksumType = ChecksumType.FULL_OBJECT,
        })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(
            S3VersionedBatchDeletes.FullMatch("[!-~]+", uploadId),
            $"CreateMultipartUpload answered an UploadId of length {uploadId?.Length ?? 0}, expected a non-empty opaque token");

        var copy = await S3Fidelity.CopyPart(s3, bucket, key, uploadId!, 1, "journal/events.log");
        var part = new PartETag { PartNumber = 1, ETag = copy.ETag, ChecksumCRC64NVME = copy.ChecksumCRC64NVME };
        var trueSum = S3Fidelity.Crc64NvmeB64(payload);
        Ensure(
            copy.ChecksumCRC64NVME == trueSum,
            $"the copied part reported ChecksumCRC64NVME {Py.Repr(copy.ChecksumCRC64NVME)}, expected {Py.Repr(trueSum)}");
        var falseSum = S3Fidelity.Crc64NvmeB64(payload[split..]);
        Ensure(falseSum != trueSum, "a suffix of the payload shares its CRC-64/NVME");

        Task<CompleteMultipartUploadResponse> Complete(string checksum) => s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            UploadId = uploadId,
            ChecksumType = ChecksumType.FULL_OBJECT,
            ChecksumCRC64NVME = checksum,
            PartETags = [part],
        });
        var answer = await S3Fidelity.ErrorPair(() => Complete(falseSum), "expected a refusal, the call returned a response");
        var digestRefusal = ("BadDigest", "The crc64nvme you specified did not match the calculated checksum.");
        Ensure(
            answer == digestRefusal,
            $"the wrong whole-object checksum was answered {S3Fidelity.Repr(answer)}, expected {S3Fidelity.Repr(digestRefusal)}");

        var absent = await S3Fidelity.HeadError(s3, bucket, key, "expected a refusal, the call returned a response");
        Ensure(absent.Code == "404", $"HeadObject after the refusal answered {S3Fidelity.Repr(absent)}");
        var openIds = (await S3Fidelity.OpenUploads(s3, bucket, key)).Keys.ToList();
        Ensure(openIds.SequenceEqual([uploadId!]), $"after the refusal the open uploads are {openIds.Count}, expected 1");

        var done = await Complete(trueSum);
        var completed = (done.ChecksumCRC64NVME, done.ChecksumType?.Value);
        Ensure(completed == (trueSum, "FULL_OBJECT"), $"the accepted completion answered {Py.Repr(completed)}");
        var head = await S3Fidelity.HeadObject(s3, bucket, key, r => r.ChecksumMode = ChecksumMode.ENABLED);
        var reported = (head.ChecksumCRC64NVME, head.ContentLength);
        Ensure(
            reported == (trueSum, payload.Length),
            $"HeadObject reported {Py.Repr(reported)}, expected {Py.Repr((trueSum, payload.Length))}");
    }
}
