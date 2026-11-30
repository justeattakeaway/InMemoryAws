// Translated from behavioral/s3/check_put_object_xxhash64_checksum_is_stored_and_returned_on_every_read.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.IO.Hashing;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-xxhash64-checksum-is-stored-and-returned-on-every-read</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectXxhash64ChecksumIsStoredAndReturnedOnEveryRead
{
    private const string Check = "put-object-xxhash64-checksum-is-stored-and-returned-on-every-read";
    private const string Key = "ledger/batch-0042.csv";

    private static readonly byte[] Body = Encoding.ASCII.GetBytes(
        "id,amount\n" + string.Concat(Enumerable.Range(0, 400).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i},{i * 7 % 1000}\n"))));

    /// <summary>
    /// A PutObject asking for XXHASH64 stores the digest of the bytes as a full-object checksum;
    /// HeadObject, GetObject and GetObjectAttributes return that value, and ListObjectsV2 the algorithm.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-xxhash64-checksum-is-stored-and-returned-on-every-read")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-xxh64-");
        var expected = Convert.ToBase64String(XxHash64.Hash(Body));

        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Body),
            ChecksumAlgorithm = ChecksumAlgorithm.XXHASH64,

            // botocore computes XXH64 itself (awscrt); the .NET SDK sends it only when given.
            ChecksumXXHASH64 = expected,
        });
        Ensure(put.ChecksumXXHASH64 == expected, $"PutObject echoed ChecksumXXHASH64 {Py.Repr(put.ChecksumXXHASH64)}, expected {Py.Repr(expected)}");
        Ensure(put.ChecksumType?.Value == "FULL_OBJECT", $"PutObject reported ChecksumType {Py.Repr(put.ChecksumType?.Value)}, expected 'FULL_OBJECT'");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumXXHASH64 == expected, $"HeadObject returned ChecksumXXHASH64 {Py.Repr(head.ChecksumXXHASH64)}, expected {Py.Repr(expected)}");
        Ensure(head.ContentLength == Body.Length, $"HeadObject ContentLength {Py.Repr(head.ContentLength)}, expected {Body.Length}");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.AsSpan().SequenceEqual(Body), $"GetObject returned {data.Length} bytes that differ from the {Body.Length} stored");
            Ensure(got.ChecksumXXHASH64 == expected, $"GetObject returned ChecksumXXHASH64 {Py.Repr(got.ChecksumXXHASH64)}, expected {Py.Repr(expected)}");
        }

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectSize],
        });
        var checksum = S3Fidelity.AllChecksumMembers(attrs.Checksum);
        Ensure(Equals(checksum.GetValueOrDefault("ChecksumXXHASH64"), expected), $"GetObjectAttributes Checksum was {Py.Repr(checksum)}, expected ChecksumXXHASH64 {Py.Repr(expected)}");
        Ensure(Equals(checksum.GetValueOrDefault("ChecksumType"), "FULL_OBJECT"), $"GetObjectAttributes ChecksumType {Py.Repr(checksum.GetValueOrDefault("ChecksumType"))}, expected 'FULL_OBJECT'");
        Ensure(attrs.ObjectSize == Body.Length, $"GetObjectAttributes ObjectSize {Py.Repr(attrs.ObjectSize)}, expected {Body.Length}");

        var listed = (await S3Fidelity.ListObjectEntries(s3, bucket)).Where(o => o.Key == Key).ToList();
        Ensure(listed.Count == 1, $"ListObjectsV2 listed the key {listed.Count} times, expected once");
        var (_, algorithms, type) = S3Fidelity.ListedChecksum(listed[0]);
        Ensure(algorithms is ["XXHASH64"], $"ListObjectsV2 ChecksumAlgorithm {Py.Repr(algorithms)}, expected ['XXHASH64']");
        Ensure(type == "FULL_OBJECT", $"ListObjectsV2 ChecksumType {Py.Repr(type)}, expected 'FULL_OBJECT'");
    }
}
