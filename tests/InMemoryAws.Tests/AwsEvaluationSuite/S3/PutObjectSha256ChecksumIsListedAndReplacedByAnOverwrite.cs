// Translated from behavioral/s3/check_put_object_sha256_checksum_is_listed_and_replaced_by_an_overwrite.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-sha256-checksum-is-listed-and-replaced-by-an-overwrite</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectSha256ChecksumIsListedAndReplacedByAnOverwrite
{
    private const string Check = "put-object-sha256-checksum-is-listed-and-replaced-by-an-overwrite";
    private const string Key = "reports/q3.txt";
    private static readonly byte[] First = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("quarter=3\nrevenue=1200\ncost=800\n", 40)));
    private static readonly byte[] Second = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("quarter=3\nrevenue=1250\ncost=790\nrevised=yes\n", 40)));

    /// <summary>
    /// A SHA256 PutObject stores the body's digest, listed and returned only on request; an overwrite
    /// uploaded with SHA512 replaces both the algorithm and the value S3 reports for the key.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-sha256-checksum-is-listed-and-replaced-by-an-overwrite")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-sha256ow-");

        var sha256 = S3Fidelity.Sha256B64(First);
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(First), ChecksumAlgorithm = ChecksumAlgorithm.SHA256 });
        Ensure(put.ChecksumSHA256 == sha256, $"PutObject echoed ChecksumSHA256 {Py.Repr(put.ChecksumSHA256)}, expected {Py.Repr(sha256)}");

        var plain = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key });
        Ensure(plain.ChecksumSHA256 is null, $"HeadObject without ChecksumMode returned ChecksumSHA256 {Py.Repr(plain.ChecksumSHA256)}");

        // This client sends GetObject without x-amz-checksum-mode, which the SDK otherwise adds
        // (botocore's response_checksum_validation="when_required").
        var bare = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is GetObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-mode", null);
            }
        });
        using (var unasked = await bare.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key }))
        {
            Ensure((await S3Fidelity.ReadBody(unasked)).AsSpan().SequenceEqual(First), "GetObject without ChecksumMode did not return the body");
            Ensure(unasked.ChecksumSHA256 is null, $"GetObject without ChecksumMode returned ChecksumSHA256 {Py.Repr(unasked.ChecksumSHA256)}");
        }

        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA256 == sha256, $"HeadObject returned ChecksumSHA256 {Py.Repr(head.ChecksumSHA256)}, expected {Py.Repr(sha256)}");
        var firstRow = await Listing(s3, bucket);
        Ensure(firstRow.Algorithms is ["SHA256"], $"ListObjectsV2 ChecksumAlgorithm {Py.Repr(firstRow.Algorithms)}, expected ['SHA256']");
        Ensure(firstRow.Type == "FULL_OBJECT", $"ListObjectsV2 ChecksumType {Py.Repr(firstRow.Type)}, expected 'FULL_OBJECT'");

        var sha512 = Convert.ToBase64String(SHA512.HashData(Second));
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = Key,
            InputStream = new MemoryStream(Second),
            ChecksumAlgorithm = ChecksumAlgorithm.SHA512,

            // botocore computes the SHA-512 itself; the .NET SDK sends it only when given.
            ChecksumSHA512 = sha512,
        });

        var secondRow = await Listing(s3, bucket);
        Ensure(secondRow.Algorithms is ["SHA512"], $"after the overwrite ListObjectsV2 ChecksumAlgorithm {Py.Repr(secondRow.Algorithms)}, expected ['SHA512']");
        Ensure(secondRow.Size == Second.Length, $"after the overwrite ListObjectsV2 Size {Py.Repr(secondRow.Size)}, expected {Second.Length}");
        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest { BucketName = bucket, Key = Key, ObjectAttributes = [ObjectAttributes.Checksum] });
        var checksum = S3Fidelity.AllChecksumMembers(attrs.Checksum);
        Ensure(Equals(checksum.GetValueOrDefault("ChecksumSHA512"), sha512), $"GetObjectAttributes Checksum was {Py.Repr(checksum)}, expected ChecksumSHA512 {Py.Repr(sha512)}");
        Ensure(!checksum.ContainsKey("ChecksumSHA256"), $"GetObjectAttributes still reported the replaced ChecksumSHA256 {Py.Repr(checksum)}");
        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure((await S3Fidelity.ReadBody(got)).AsSpan().SequenceEqual(Second), "GetObject after the overwrite did not return the second body");
        Ensure(
            got.ChecksumSHA512 == sha512 && got.ChecksumSHA256 is null,
            $"GetObject reported SHA512 {Py.Repr(got.ChecksumSHA512)} and SHA256 {Py.Repr(got.ChecksumSHA256)}");
    }

    /// <summary><c>_listing(s3, bucket)</c>: the one ListObjectsV2 entry of the key.</summary>
    private static async Task<(List<string>? Algorithms, string? Type, long? Size)> Listing(IAmazonS3 s3, string bucket)
    {
        var rows = (await S3Fidelity.ListObjectEntries(s3, bucket)).Where(o => o.Key == Key).ToList();
        Ensure(rows.Count == 1, $"ListObjectsV2 listed the key {rows.Count} times, expected once");
        var (_, algorithms, type) = S3Fidelity.ListedChecksum(rows[0]);
        return (algorithms, type, rows[0].Size);
    }
}
