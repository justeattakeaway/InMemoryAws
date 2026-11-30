// Translated from behavioral/s3/check_put_object_xxhash128_checksum_is_stored_and_served_back.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.IO.Hashing;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-xxhash128-checksum-is-stored-and-served-back</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectXxhash128ChecksumIsStoredAndServedBack
{
    private const string Check = "put-object-xxhash128-checksum-is-stored-and-served-back";

    private static readonly byte[] Payload =
        [.. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 19).SelectMany(b => b), .. "tail-marker"u8.ToArray()];

    /// <summary>
    /// PutObject with an XXHASH128 checksum stores it as the object's full-object checksum, and
    /// GetObject, HeadObject and GetObjectAttributes return that XXH3-128 digest of the stored bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-xxhash128-checksum-is-stored-and-served-back")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-xxh128-");
        const string key = "blobs/xxhash128.bin";
        var digest = Convert.ToBase64String(XxHash128.Hash(Payload));

        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(Payload),
            ChecksumAlgorithm = ChecksumAlgorithm.XXHASH128,
            ChecksumXXHASH128 = digest,
        });
        Ensure(put.ChecksumXXHASH128 == digest, $"PutObject answered ChecksumXXHASH128 {Py.Repr(put.ChecksumXXHASH128)}, expected {Py.Repr(digest)}");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.AsSpan().SequenceEqual(Payload), $"GetObject returned {data.Length} bytes unlike the {Payload.Length} stored");
            Ensure(got.ChecksumXXHASH128 == digest, $"GetObject ChecksumMode=ENABLED gave ChecksumXXHASH128 {Py.Repr(got.ChecksumXXHASH128)}, expected {Py.Repr(digest)}");
            Ensure(got.ChecksumType?.Value == "FULL_OBJECT", $"GetObject gave ChecksumType {Py.Repr(got.ChecksumType?.Value)}, expected 'FULL_OBJECT'");
        }

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumXXHASH128 == digest, $"HeadObject ChecksumMode=ENABLED gave {Py.Repr(head.ChecksumXXHASH128)}, expected {Py.Repr(digest)}");

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest { BucketName = bucket, Key = key, ObjectAttributes = [ObjectAttributes.Checksum] });
        var stored = S3Fidelity.AllChecksumMembers(attrs.Checksum);
        Ensure(Equals(stored.GetValueOrDefault("ChecksumXXHASH128"), digest), $"GetObjectAttributes Checksum {Py.Repr(stored)}, expected ChecksumXXHASH128 {Py.Repr(digest)}");
        Ensure(Equals(stored.GetValueOrDefault("ChecksumType"), "FULL_OBJECT"), $"GetObjectAttributes ChecksumType {Py.Repr(stored.GetValueOrDefault("ChecksumType"))}, expected 'FULL_OBJECT'");
    }
}
