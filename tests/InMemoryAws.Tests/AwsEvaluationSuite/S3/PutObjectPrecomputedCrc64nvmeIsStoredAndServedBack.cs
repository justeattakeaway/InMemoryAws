// Translated from behavioral/s3/check_put_object_precomputed_crc64nvme_is_stored_and_served_back.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-precomputed-crc64nvme-is-stored-and-served-back</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectPrecomputedCrc64nvmeIsStoredAndServedBack
{
    private const string Check = "put-object-precomputed-crc64nvme-is-stored-and-served-back";

    private static readonly byte[] Payload = Encoding.ASCII.GetBytes(string.Concat(
        Enumerable.Repeat("ledger line 0001: opening balance 42.17\nledger line 0002: deposit 8.03\n", 37)));

    /// <summary>
    /// A PutObject carrying a precomputed CRC64NVME is stored with that full-object checksum, which
    /// GetObject, HeadObject and GetObjectAttributes return beside the unchanged bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-precomputed-crc64nvme-is-stored-and-served-back")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-crc64nv-");
        const string key = "statements/crc64nvme.txt";
        var expected = S3Fidelity.Crc64NvmeB64(Payload);

        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(Payload),
            ChecksumAlgorithm = ChecksumAlgorithm.CRC64NVME,
            ChecksumCRC64NVME = expected,
        });
        Ensure(put.ChecksumCRC64NVME == expected, $"PutObject answered ChecksumCRC64NVME {Py.Repr(put.ChecksumCRC64NVME)}, expected {Py.Repr(expected)}");
        Ensure(put.ChecksumType?.Value == "FULL_OBJECT", $"PutObject answered ChecksumType {Py.Repr(put.ChecksumType?.Value)}, expected 'FULL_OBJECT'");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(body.AsSpan().SequenceEqual(Payload), $"GetObject returned {body.Length} bytes that differ from the {Payload.Length} sent");
            Ensure(got.ChecksumCRC64NVME == expected, $"GetObject ChecksumMode=ENABLED returned {Py.Repr(got.ChecksumCRC64NVME)}, expected {Py.Repr(expected)}");
            Ensure(got.ChecksumType?.Value == "FULL_OBJECT", $"GetObject returned ChecksumType {Py.Repr(got.ChecksumType?.Value)}, expected 'FULL_OBJECT'");
            var members = S3Fidelity.AllChecksumMembers(got);
            Ensure(
                !members.ContainsKey("ChecksumSHA256") && !members.ContainsKey("ChecksumCRC32"),
                $"GetObject returned a checksum of another algorithm: {Py.Repr(members.Keys.Order(StringComparer.Ordinal).ToList())}");
        }

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumCRC64NVME == expected, $"HeadObject ChecksumMode=ENABLED returned {Py.Repr(head.ChecksumCRC64NVME)}, expected {Py.Repr(expected)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectSize],
        });
        Ensure(attrs.ObjectSize == Payload.Length, $"GetObjectAttributes ObjectSize {Py.Repr(attrs.ObjectSize)}, expected {Payload.Length}");
        var checksum = S3Fidelity.AllChecksumMembers(attrs.Checksum);
        Ensure(
            Equals(checksum.GetValueOrDefault("ChecksumCRC64NVME"), expected),
            $"GetObjectAttributes Checksum {Py.Repr(checksum)}, expected ChecksumCRC64NVME {Py.Repr(expected)}");
        Ensure(
            Equals(checksum.GetValueOrDefault("ChecksumType"), "FULL_OBJECT"),
            $"GetObjectAttributes ChecksumType {Py.Repr(checksum.GetValueOrDefault("ChecksumType"))}, expected 'FULL_OBJECT'");
    }
}
