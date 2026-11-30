// Translated from behavioral/s3/check_annotation_crc32c_algorithm_digest_follows_an_overwritten_payload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-crc32c-algorithm-digest-follows-an-overwritten-payload</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationCrc32cAlgorithmDigestFollowsAnOverwrittenPayload
{
    /// <summary>
    /// An annotation written with ChecksumAlgorithm CRC32C stores the CRC32C of its payload, and
    /// overwriting the same annotation name replaces both the payload and that stored digest.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-crc32c-algorithm-digest-follows-an-overwritten-payload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-anncrc32c-");

        const string key = "reports/quarterly.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "region,total\nwest,41\n" });

        var first = "{\"status\": \"draft\", \"owner\": \"finance\"}"u8.ToArray();
        var put1 = await S3Fidelity.PutAnnotation(s3, bucket, key, "review", first, checksumAlgorithm: "CRC32C");
        Ensure(
            put1.ChecksumCRC32C == S3Fidelity.Crc32CB64(first),
            $"PutObjectAnnotation returned ChecksumCRC32C={Py.Repr(put1.ChecksumCRC32C)}, expected {Py.Repr(S3Fidelity.Crc32CB64(first))} computed over the payload");
        var (body, stored) = await Read(s3, bucket, key, "review");
        Ensure(body.SequenceEqual(first), $"GetObjectAnnotation returned {Py.Repr(body)}, wrote {Py.Repr(first)}");
        Ensure(stored == S3Fidelity.Crc32CB64(first), $"the stored ChecksumCRC32C is {Py.Repr(stored)}, expected {Py.Repr(S3Fidelity.Crc32CB64(first))}");

        var second = "{\"status\": \"approved\", \"owner\": \"finance\", \"approver\": \"audit\"}"u8.ToArray();
        var put2 = await S3Fidelity.PutAnnotation(s3, bucket, key, "review", second, checksumAlgorithm: "CRC32C");
        Ensure(
            put2.ChecksumCRC32C == S3Fidelity.Crc32CB64(second),
            $"the overwrite returned ChecksumCRC32C={Py.Repr(put2.ChecksumCRC32C)}, expected {Py.Repr(S3Fidelity.Crc32CB64(second))}");
        (body, stored) = await Read(s3, bucket, key, "review");
        Ensure(body.SequenceEqual(second), $"after the overwrite GetObjectAnnotation returned {Py.Repr(body)}");
        Ensure(
            stored == S3Fidelity.Crc32CB64(second),
            $"after the overwrite the stored ChecksumCRC32C is {Py.Repr(stored)}, expected {Py.Repr(S3Fidelity.Crc32CB64(second))}, not the first payload's {Py.Repr(S3Fidelity.Crc32CB64(first))}");

        var listed = await S3Fidelity.ListAnnotations(s3, bucket, key);
        var names = S3Fidelity.AnnotationNames(listed);
        Ensure(names.SequenceEqual(["review"]), $"ListObjectAnnotations named {Py.Repr(names)}, expected one 'review'");
    }

    /// <summary><c>_read(s3, bucket, key, name)</c>: the payload and its stored CRC32C, read in checksum mode.</summary>
    private static async Task<(byte[] Body, string? Stored)> Read(Amazon.S3.IAmazonS3 s3, string bucket, string key, string name)
    {
        var (payload, response) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        return (payload, response.ChecksumCRC32C);
    }
}
