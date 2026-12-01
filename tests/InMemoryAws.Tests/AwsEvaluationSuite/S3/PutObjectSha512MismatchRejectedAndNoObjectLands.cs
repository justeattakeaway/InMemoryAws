// Translated from behavioral/s3/check_put_object_sha512_mismatch_rejected_and_no_object_lands.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-sha512-mismatch-rejected-and-no-object-lands</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectSha512MismatchRejectedAndNoObjectLands
{
    /// <summary>
    /// PutObject carrying a SHA-512 that does not match its body is refused with BadDigest and
    /// stores nothing, while the same body with its true SHA-512 is stored under that checksum.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-sha512-mismatch-rejected-and-no-object-lands")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-sha512bad-");

        var body = Encoding.ASCII.GetBytes("invoice batch " + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
        var trueSum = Sha512B64(body);
        var wrongSum = Sha512B64([.. body, (byte)'\n']);

        Task<PutObjectResponse> Put(string key, string checksum) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ChecksumSHA512 = checksum,
        });

        var (code, message) = await S3Fidelity.ErrorPair(() => Put("refused.txt", wrongSum), "expected the call to be refused, but it succeeded");
        Ensure(code == "BadDigest", $"a mismatched SHA-512 was refused with code {Py.Repr(code)}");
        Ensure(message == "The SHA512 you specified did not match the calculated checksum.", $"a mismatched SHA-512 was refused with message {Py.Repr(message)}");
        var missing = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, "refused.txt"), "expected the call to be refused, but it succeeded");
        Ensure(missing.Code == "404", $"after the refusal HeadObject on the key answered {S3Fidelity.Repr(missing)}");
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).KeyCount;
        Ensure(listed == 0, $"after the refusal the bucket lists {Py.Repr(listed)} keys, expected 0");

        var put = await Put("accepted.txt", trueSum);
        Ensure(put.ChecksumSHA512 == trueSum, $"the matching upload echoed ChecksumSHA512={Py.Repr(put.ChecksumSHA512)}, sent {Py.Repr(trueSum)}");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "accepted.txt", ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA512 == trueSum, $"the stored object reports ChecksumSHA512={Py.Repr(head.ChecksumSHA512)}, expected {Py.Repr(trueSum)}");
        Ensure(head.ContentLength == body.Length, $"the stored object is {Py.Repr(head.ContentLength)} bytes, wrote {body.Length}");
    }

    private static string Sha512B64(byte[] data) => Convert.ToBase64String(SHA512.HashData(data));
}
