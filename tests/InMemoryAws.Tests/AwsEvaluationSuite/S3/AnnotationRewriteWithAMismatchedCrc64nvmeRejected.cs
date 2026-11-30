// Translated from behavioral/s3/check_annotation_rewrite_with_a_mismatched_crc64nvme_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-rewrite-with-a-mismatched-crc64nvme-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationRewriteWithAMismatchedCrc64nvmeRejected
{
    private const string Check = "annotation-rewrite-with-a-mismatched-crc64nvme-rejected";

    /// <summary>
    /// An annotation rewrite whose ChecksumCRC64NVME is not its payload's is refused with BadDigest
    /// and leaves the stored payload and checksum as they were; the true digest replaces them.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-rewrite-with-a-mismatched-crc64nvme-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annbadcrc-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "media/clip-0193.mov";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream([0, 0, 0, 0x18, .. "ftypqt  placeholder"u8.ToArray()]) });
        const string name = "transcript-status";

        var original = "status: draft; language: en; reviewer: none"u8.ToArray();
        await S3Fidelity.PutAnnotation(s3, bucket, key, name, original, configure: r => r.ChecksumCRC64NVME = S3Fidelity.Crc64NvmeB64(original));
        var first = await Read(s3, bucket, key, name);
        Ensure(
            first.Body.SequenceEqual(original) && first.Checksum == S3Fidelity.Crc64NvmeB64(original),
            $"the first annotation reads back as ({Py.Repr(first.Body)}, {Py.Repr(first.Checksum)})");

        var update = "status: final; language: en; reviewer: desk-2"u8.ToArray();
        await ExpectRefusal(
            () => S3Fidelity.PutAnnotation(s3, bucket, key, name, update, configure: r => r.ChecksumCRC64NVME = S3Fidelity.Crc64NvmeB64(original)),
            "BadDigest", "The CRC64NVME you specified did not match the calculated checksum.",
            "a rewrite sent with the previous payload's CRC64NVME");
        var kept = await Read(s3, bucket, key, name);
        Ensure(
            kept.Body.SequenceEqual(original) && kept.Checksum == S3Fidelity.Crc64NvmeB64(original),
            $"after the refused rewrite the annotation reads ({Py.Repr(kept.Body)}, {Py.Repr(kept.Checksum)}), want the original payload and its checksum {Py.Repr(S3Fidelity.Crc64NvmeB64(original))}");
        var listed = S3Fidelity.AnnotationNames(await S3Fidelity.ListAnnotations(s3, bucket, key));
        Ensure(listed.SequenceEqual([name]), $"after the refusal the object lists annotations {Py.Repr(listed)}");

        var accepted = await S3Fidelity.PutAnnotation(s3, bucket, key, name, update, configure: r => r.ChecksumCRC64NVME = S3Fidelity.Crc64NvmeB64(update));
        Ensure(
            accepted.ChecksumCRC64NVME == S3Fidelity.Crc64NvmeB64(update),
            $"the rewrite with its true digest returned {Py.Repr(accepted.ChecksumCRC64NVME)}");
        var replaced = await Read(s3, bucket, key, name);
        Ensure(
            replaced.Body.SequenceEqual(update) && replaced.Checksum == S3Fidelity.Crc64NvmeB64(update),
            $"the accepted rewrite reads back as ({Py.Repr(replaced.Body)}, {Py.Repr(replaced.Checksum)})");
    }

    /// <summary><c>_expect_refusal(fn, code, message, context)</c>: refused with exactly this code and message.</summary>
    private static async Task ExpectRefusal(Func<Task> call, string code, string message, string context)
    {
        var error = await FidelityContext.CaptureError(call) ?? throw Fail($"{context} was accepted, expected {code}");
        var got = (error.Code, error.Message);
        Ensure(got == (code, message), $"{context} answered {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr((code, message))}");
    }

    /// <summary><c>_read(s3, bucket, key, name)</c>: the payload and its CRC64NVME, read in checksum mode.</summary>
    private static async Task<(byte[] Body, string? Checksum)> Read(IAmazonS3 s3, string bucket, string key, string name)
    {
        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        return (body, got.ChecksumCRC64NVME);
    }
}
