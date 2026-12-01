// Translated from behavioral/s3/check_annotation_sha512_algorithm_digest_covers_a_payload_at_the_one_mib_maximum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-sha512-algorithm-digest-covers-a-payload-at-the-one-mib-maximum</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationSha512AlgorithmDigestCoversAPayloadAtTheOneMibMaximum
{
    private const int MaxPayload = 1024 * 1024;

    /// <summary>
    /// An annotation of exactly 1 MiB written with ChecksumAlgorithm SHA512 is accepted, and S3
    /// stores and returns the SHA-512 of the whole payload beside the full payload bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-sha512-algorithm-digest-covers-a-payload-at-the-one-mib-maximum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annsha512-");

        const string key = "ledgers/2024.parquet";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "PAR1" });

        var payload = Payload(MaxPayload);
        Ensure(payload.Length == MaxPayload, $"built a {payload.Length}-byte payload");
        var expected = S3Fidelity.AnnotationChecksum("SHA512", payload);

        var put = await S3Fidelity.PutAnnotation(s3, bucket, key, "lineage", payload, checksumAlgorithm: "SHA512");
        Ensure(
            put.ChecksumSHA512 == expected,
            $"PutObjectAnnotation returned ChecksumSHA512={Py.Repr(put.ChecksumSHA512)}, expected {Py.Repr(expected)} over the {MaxPayload}-byte payload");

        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "lineage", checksumMode: true);
        Ensure(body.Length == MaxPayload, $"GetObjectAnnotation returned {body.Length} bytes");
        Ensure(got.ContentLength == MaxPayload, $"GetObjectAnnotation reported ContentLength {Py.Repr(got.ContentLength)}");
        Ensure(S3Fidelity.AnnotationChecksum("SHA512", body) == expected, "the returned payload bytes differ from those written");
        Ensure(got.ChecksumSHA512 == expected, $"the stored ChecksumSHA512 is {Py.Repr(got.ChecksumSHA512)}, expected {Py.Repr(expected)}");
    }

    /// <summary><c>_payload(size)</c>: deterministic UTF-8 text of exactly <paramref name="size"/> bytes, varying line by line.</summary>
    private static byte[] Payload(int size)
    {
        var text = new System.Text.StringBuilder();
        for (var n = 0; text.Length < size; n++)
        {
            text.Append(CultureInfo.InvariantCulture, $"row {n:D7} amount {(n * 37) % 10007:D5}\n");
        }

        return System.Text.Encoding.ASCII.GetBytes(text.ToString(0, size));
    }
}
