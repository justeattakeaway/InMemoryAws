// Translated from behavioral/s3/check_annotation_sha1_algorithm_digest_leaves_the_object_checksum_unchanged.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-sha1-algorithm-digest-leaves-the-object-checksum-unchanged</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationSha1AlgorithmDigestLeavesTheObjectChecksumUnchanged
{
    /// <summary>
    /// An annotation written with ChecksumAlgorithm SHA1 stores the SHA-1 of its own payload, while
    /// the parent object keeps only its CRC32 checksum and its ETag.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-sha1-algorithm-digest-leaves-the-object-checksum-unchanged")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annsha1-");

        const string key = "images/scan-0042.txt";
        var content = "scan 42: two pages, grayscale\n"u8.ToArray();
        var obj = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(content),
            ChecksumAlgorithm = ChecksumAlgorithm.CRC32,
        });
        Ensure(
            obj.ChecksumCRC32 == S3Fidelity.Crc32B64(content),
            $"PutObject returned ChecksumCRC32={Py.Repr(obj.ChecksumCRC32)}, expected {Py.Repr(S3Fidelity.Crc32B64(content))}");

        var payload = "classification: invoice\nconfidence: high\n"u8.ToArray();
        var sha1 = S3Fidelity.AnnotationChecksum("SHA1", payload);
        var put = await S3Fidelity.PutAnnotation(s3, bucket, key, "classifier", payload, checksumAlgorithm: "SHA1");
        Ensure(
            put.ChecksumSHA1 == sha1,
            $"PutObjectAnnotation returned ChecksumSHA1={Py.Repr(put.ChecksumSHA1)}, expected {Py.Repr(sha1)} computed over the payload");

        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "classifier", checksumMode: true);
        Ensure(body.SequenceEqual(payload), $"GetObjectAnnotation returned {Py.Repr(body)}, wrote {Py.Repr(payload)}");
        Ensure(got.ChecksumSHA1 == sha1, $"the stored annotation ChecksumSHA1 is {Py.Repr(got.ChecksumSHA1)}, expected {Py.Repr(sha1)}");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(
            head.ChecksumCRC32 == S3Fidelity.Crc32B64(content),
            $"after annotating, the object reports ChecksumCRC32={Py.Repr(head.ChecksumCRC32)}, expected its own {Py.Repr(S3Fidelity.Crc32B64(content))}");
        Ensure(head.ChecksumSHA1 is null, $"the object picked up the annotation's SHA-1: ChecksumSHA1={Py.Repr(head.ChecksumSHA1)}");
        Ensure(head.ETag == obj.ETag, $"annotating changed the object ETag from {Py.Repr(obj.ETag)} to {Py.Repr(head.ETag)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(data.SequenceEqual(content), $"the object body became {Py.Repr(data)} after it was annotated");
    }
}
