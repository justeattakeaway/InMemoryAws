// Translated from behavioral/s3/check_annotation_read_checksum_mode_outside_enabled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-read-checksum-mode-outside-enabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationReadChecksumModeOutsideEnabledRejected
{
    private static readonly byte[] Payload = "{\"reviewer\": \"qa\", \"verdict\": \"pass\"}"u8.ToArray();
    private static readonly string PayloadCrc32 = S3Fidelity.Crc32B64(Payload);

    /// <summary>
    /// An annotation read accepts only ENABLED as its checksum mode: DISABLED is refused as an
    /// invalid header value, while ENABLED returns the payload with the CRC32 stored at write time.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-read-checksum-mode-outside-enabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3acm-");
        const string key = "reports/quarterly.csv";
        const string name = "audit";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "region,total\nwest,12\n" });

        var written = await S3Fidelity.PutAnnotation(s3, bucket, key, name, Payload, checksumAlgorithm: "CRC32");
        Ensure(
            written.ChecksumCRC32 == PayloadCrc32,
            $"the annotation write returned CRC32 {Py.Repr(written.ChecksumCRC32)}, the payload's CRC32 is {Py.Repr(PayloadCrc32)}");

        // The .NET SDK sends x-amz-checksum-mode only as ENABLED: the read boto3 sends goes out raw.
        var (status, code, msg) = await S3Fidelity.SignedRaw(
            ctx, "GET", bucket, key, [("annotation", ""), ("annotationName", name)],
            new Dictionary<string, string> { ["x-amz-checksum-mode"] = "DISABLED" });
        Ensure(status >= 300, $"expected the call to be refused, but it succeeded with HTTP {status}");
        Ensure(code == "InvalidRequest", $"checksum mode DISABLED answered {Py.Repr(code)} ({Py.Repr(msg)})");
        Ensure(msg == "Value for x-amz-checksum-mode header is invalid.", $"checksum mode DISABLED answered the message {Py.Repr(msg)}");

        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        Ensure(body.SequenceEqual(Payload), $"the annotation read back as {Py.Repr(body)}");
        Ensure(
            got.ChecksumCRC32 == PayloadCrc32,
            $"checksum mode ENABLED returned CRC32 {Py.Repr(got.ChecksumCRC32)}, the payload's CRC32 is {Py.Repr(PayloadCrc32)}");
    }
}
