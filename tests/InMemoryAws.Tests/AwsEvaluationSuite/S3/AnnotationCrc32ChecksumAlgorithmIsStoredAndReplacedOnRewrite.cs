// Translated from behavioral/s3/check_annotation_crc32_checksum_algorithm_is_stored_and_replaced_on_rewrite.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-crc32-checksum-algorithm-is-stored-and-replaced-on-rewrite</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationCrc32ChecksumAlgorithmIsStoredAndReplacedOnRewrite
{
    /// <summary>
    /// An annotation written with ChecksumAlgorithm CRC32 stores the CRC32 of its payload, and
    /// rewriting the same name under SHA256 replaces both payload and checksum, leaving no CRC32.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-crc32-checksum-algorithm-is-stored-and-replaced-on-rewrite")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-anncrc-");

        const string key = "reports/q3.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "region,total\nwest,12\n" });
        const string name = "review-state";

        var first = System.Text.Encoding.UTF8.GetBytes($"{{\"state\": \"draft\", \"token\": \"{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8))}\"}}");
        var put1 = await S3Fidelity.PutAnnotation(s3, bucket, key, name, first, checksumAlgorithm: "CRC32");
        Ensure(
            put1.ChecksumCRC32 == S3Fidelity.Crc32B64(first),
            $"PutObjectAnnotation returned ChecksumCRC32={Py.Repr(put1.ChecksumCRC32)}, the CRC32 of the payload is {Py.Repr(S3Fidelity.Crc32B64(first))}");
        var (body1, read1) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        Ensure(body1.SequenceEqual(first), $"GetObjectAnnotation returned {Py.Repr(body1)}, wrote {Py.Repr(first)}");
        var checksums1 = S3Fidelity.AnnotationChecksumMembers(read1);
        Ensure(
            Py.Equal(checksums1, new Dictionary<string, object?> { ["ChecksumCRC32"] = S3Fidelity.Crc32B64(first) }),
            $"the CRC32 annotation reads back with checksums {Py.Repr(checksums1)}");

        var second = System.Text.Encoding.UTF8.GetBytes($"{{\"state\": \"approved\", \"token\": \"{Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8))}\"}}");
        var put2 = await S3Fidelity.PutAnnotation(s3, bucket, key, name, second, checksumAlgorithm: "SHA256");
        Ensure(put2.ETag != put1.ETag, $"rewriting the annotation with a different payload kept ETag {Py.Repr(put2.ETag)}");
        var (body2, read2) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        Ensure(body2.SequenceEqual(second), $"after the rewrite GetObjectAnnotation returned {Py.Repr(body2)}");
        var checksums2 = S3Fidelity.AnnotationChecksumMembers(read2);
        var sha256 = S3Fidelity.AnnotationChecksum("SHA256", second);
        Ensure(
            Py.Equal(checksums2, new Dictionary<string, object?> { ["ChecksumSHA256"] = sha256 }),
            $"after the rewrite the annotation reports checksums {Py.Repr(checksums2)}, expected only ChecksumSHA256={Py.Repr(sha256)}");

        var names = await S3Fidelity.AllAnnotationNames(s3, bucket, key);
        Ensure(names.SequenceEqual([name]), $"after the rewrite the object lists annotations {Py.Repr(names)}");
    }
}
