// Translated from behavioral/s3/check_put_object_sha512_checksum_algorithm_round_trips.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-sha512-checksum-algorithm-round-trips</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectSha512ChecksumAlgorithmRoundTrips
{
    /// <summary>
    /// An object written with ChecksumAlgorithm SHA512 stores the SHA-512 of its bytes as a
    /// full-object checksum, and HeadObject, GetObject and GetObjectAttributes all report that value.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-sha512-checksum-algorithm-round-trips")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-sha512-");

        const string key = "archive/ledger.bin";
        var body = Encoding.ASCII.GetBytes("ledger block " + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(48)));
        var expected = Convert.ToBase64String(SHA512.HashData(body));

        var put = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ChecksumAlgorithm = ChecksumAlgorithm.SHA512,

            // botocore computes the SHA-512 itself; the .NET SDK sends it only when given.
            ChecksumSHA512 = expected,
        });
        Ensure(put.ChecksumSHA512 == expected, $"PutObject returned ChecksumSHA512={Py.Repr(put.ChecksumSHA512)}, the SHA-512 of the body is {Py.Repr(expected)}");
        Ensure(put.ChecksumType?.Value == "FULL_OBJECT", $"PutObject returned ChecksumType={Py.Repr(put.ChecksumType?.Value)}, expected 'FULL_OBJECT'");

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA512 == expected, $"HeadObject reported ChecksumSHA512={Py.Repr(head.ChecksumSHA512)}, expected {Py.Repr(expected)}");
        var others = S3Fidelity.AllChecksumMembers(head).Keys.Where(k => k is not ("ChecksumSHA512" or "ChecksumType")).Order(StringComparer.Ordinal).ToList();
        Ensure(others.Count == 0, $"HeadObject reported other checksums beside SHA512: {Py.Repr(others)}");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.AsSpan().SequenceEqual(body), $"GetObject returned {data.Length} bytes that differ from the {body.Length} written");
            Ensure(got.ChecksumSHA512 == expected, $"GetObject reported ChecksumSHA512={Py.Repr(got.ChecksumSHA512)}, expected {Py.Repr(expected)}");
        }

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest { BucketName = bucket, Key = key, ObjectAttributes = [ObjectAttributes.Checksum] });
        var checksum = S3Fidelity.AllChecksumMembers(attrs.Checksum);
        Ensure(Equals(checksum.GetValueOrDefault("ChecksumSHA512"), expected), $"GetObjectAttributes reported Checksum={Py.Repr(checksum)}, expected ChecksumSHA512={Py.Repr(expected)}");
        Ensure(Equals(checksum.GetValueOrDefault("ChecksumType"), "FULL_OBJECT"), $"GetObjectAttributes reported ChecksumType={Py.Repr(checksum.GetValueOrDefault("ChecksumType"))}");
    }
}
