// Translated from behavioral/s3/check_annotation_payload_checksums_echo_on_get_with_checksum_mode.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-payload-checksums-echo-on-get-with-checksum-mode</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationPayloadChecksumsEchoOnGetWithChecksumMode
{
    /// <summary>
    /// Each annotation keeps the payload checksum it was written with: PutObjectAnnotation echoes it
    /// and GetObjectAnnotation with ChecksumMode ENABLED returns it beside the exact payload bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-payload-checksums-echo-on-get-with-checksum-mode")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annsum-");

        const string key = "ledger/entry.json";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "{\"entry\": 1}" });

        var written = new Dictionary<string, (string Algorithm, byte[] Payload, string Value)>();
        foreach (var algorithm in new[] { "CRC32", "SHA1", "SHA256", "SHA512", "MD5" })
        {
            var name = $"digest-{algorithm.ToLowerInvariant()}";
            var payload = System.Text.Encoding.UTF8.GetBytes($"reviewed with {algorithm} at stage {written.Count + 1}");
            var value = S3Fidelity.AnnotationChecksum(algorithm, payload);
            var put = await S3Fidelity.PutAnnotation(s3, bucket, key, name, payload, configure: r => S3Fidelity.SetAnnotationChecksum(r, algorithm, value));
            var echoed = S3Fidelity.AnnotationChecksumMember(put, algorithm);
            Ensure(echoed == value, $"PutObjectAnnotation {Py.Repr(name)} echoed Checksum{algorithm}={Py.Repr(echoed)}, sent {Py.Repr(value)}");
            written[name] = (algorithm, payload, value);
        }

        foreach (var (name, (algorithm, payload, value)) in written)
        {
            var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
            Ensure(body.SequenceEqual(payload), $"annotation {Py.Repr(name)} returned {Py.Repr(body)}, expected {Py.Repr(payload)}");
            var stored = S3Fidelity.AnnotationChecksumMember(got, algorithm);
            Ensure(
                stored == value,
                $"GetObjectAnnotation {Py.Repr(name)} returned Checksum{algorithm}={Py.Repr(stored)}, expected {Py.Repr(value)} computed over the payload");
        }

        var names = await S3Fidelity.SortedAnnotationNames(s3, bucket, key);
        var expected = written.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(names.SequenceEqual(expected), $"ListObjectAnnotations named {Py.Repr(names)}, wrote {Py.Repr(expected)}");
    }
}
