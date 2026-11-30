// Translated from behavioral/s3/check_annotation_crc64nvme_checksum_is_stored_and_returned_per_payload.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.annotation-crc64nvme-checksum-is-stored-and-returned-per-payload</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnnotationCrc64nvmeChecksumIsStoredAndReturnedPerPayload
{
    private const string Check = "annotation-crc64nvme-checksum-is-stored-and-returned-per-payload";

    /// <summary>
    /// An annotation written with ChecksumAlgorithm CRC64NVME keeps the CRC-64/NVME of its payload:
    /// the put returns it, a checksum-mode read returns it with the bytes, and a rewrite replaces it.
    /// </summary>
    [Test]
    [DisplayName("s3.annotation-crc64nvme-checksum-is-stored-and-returned-per-payload")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-anncrc64-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "shipments/manifest-07.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "sku,qty\nA-100,4\nB-220,9\n" });
        const string name = "inspection-note";

        var first = "{\"inspector\": \"station-3\", \"verdict\": \"accepted\", \"pallets\": 4}"u8.ToArray();
        var firstSum = S3Fidelity.Crc64NvmeB64(first);
        var put = await S3Fidelity.PutAnnotation(s3, bucket, key, name, first, checksumAlgorithm: "CRC64NVME");
        Ensure(
            put.ChecksumCRC64NVME == firstSum,
            $"PutObjectAnnotation returned ChecksumCRC64NVME={Py.Repr(put.ChecksumCRC64NVME)}; the CRC-64/NVME of the payload is {Py.Repr(firstSum)}");

        var (body, got) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        Ensure(body.SequenceEqual(first), $"GetObjectAnnotation returned {Py.Repr(body)}, wrote {Py.Repr(first)}");
        Ensure(
            got.ChecksumCRC64NVME == firstSum,
            $"GetObjectAnnotation returned ChecksumCRC64NVME={Py.Repr(got.ChecksumCRC64NVME)}, want the stored {Py.Repr(firstSum)}");
        Ensure(
            got.ChecksumType?.Value == "FULL_OBJECT",
            $"a single-payload CRC64NVME checksum reads back as ChecksumType {Py.Repr(got.ChecksumType?.Value)}, want 'FULL_OBJECT'");

        var second = "{\"inspector\": \"station-5\", \"verdict\": \"held\", \"pallets\": 3}"u8.ToArray();
        var secondSum = S3Fidelity.Crc64NvmeB64(second);
        Ensure(secondSum != firstSum, "the two payloads must carry different checksums");
        var again = await S3Fidelity.PutAnnotation(s3, bucket, key, name, second, checksumAlgorithm: "CRC64NVME");
        Ensure(
            again.ChecksumCRC64NVME == secondSum,
            $"the rewrite returned ChecksumCRC64NVME={Py.Repr(again.ChecksumCRC64NVME)}, want {Py.Repr(secondSum)}");
        var (rebody, reread) = await S3Fidelity.ReadAnnotation(s3, bucket, key, name, checksumMode: true);
        Ensure(rebody.SequenceEqual(second), "the rewrite did not replace the payload");
        Ensure(
            reread.ChecksumCRC64NVME == secondSum,
            $"after the rewrite GetObjectAnnotation returned ChecksumCRC64NVME={Py.Repr(reread.ChecksumCRC64NVME)}, want {Py.Repr(secondSum)} rather than the first payload's {Py.Repr(firstSum)}");
    }
}
