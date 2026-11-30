// Translated from behavioral/s3/check_put_object_sha512_algorithm_header_without_a_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-sha512-algorithm-header-without-a-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectSha512AlgorithmHeaderWithoutAChecksumRejected
{
    /// <summary>
    /// PutObject naming SHA512 in x-amz-sdk-checksum-algorithm but sending neither the SHA-512 nor a
    /// trailer is refused and stores nothing; the same upload with its SHA-512 header is stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-sha512-algorithm-header-without-a-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-sha512hdr-");

        var body = Encoding.ASCII.GetBytes("manifest entry " + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)));
        var digest = Convert.ToBase64String(SHA512.HashData(body));

        Task<PutObjectResponse> Put(string key) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ChecksumSHA512 = digest,
        });

        // before-sign.s3.PutObject (_announce_without_value) drops the SHA-512 the upload carries and
        // keeps x-amz-sdk-checksum-algorithm SHA512. The .NET SDK puts a precomputed checksum header back
        // after a before-sign hook runs, so this one upload goes out as the hook leaves it: a raw PUT,
        // SigV4-signed, with the algorithm header and no x-amz-checksum-sha512.
        var (url, host, path) = S3Fidelity.PathStyleTarget(ctx.Region, bucket, "unannounced.txt");
        var announce = new Dictionary<string, string> { ["x-amz-sdk-checksum-algorithm"] = "SHA512" };
        var (status, _, refusal) = await S3Fidelity.Send(
            ctx, "PUT", url, S3Fidelity.SignHeaders(ctx.Region, "PUT", host, path, body, FidelityTime.UtcNow.UtcDateTime, announce), body);
        Ensure(status >= 300, $"expected the call to be refused, but it succeeded ({status})");
        var refused = S3Fidelity.XmlCodeMessage(refusal);
        var (code, message) = refused;
        Ensure(code == "InvalidRequest", $"the upload with no SHA-512 value was refused with code {Py.Repr(code)}");
        Ensure(
            message == "x-amz-sdk-checksum-algorithm specified, but no corresponding x-amz-checksum-* "
                + "or x-amz-trailer headers were found.",
            $"the upload with no SHA-512 value was refused with message {Py.Repr(message)}");
        var gone = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, "unannounced.txt"), "expected the call to be refused, but it succeeded");
        Ensure(gone.Code == "404", $"after the refusal HeadObject on the key answered {S3Fidelity.Repr(gone)}");

        var put = await Put("announced.txt");
        Ensure(put.ChecksumSHA512 == digest, $"the upload with its SHA-512 echoed ChecksumSHA512={Py.Repr(put.ChecksumSHA512)}");
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "announced.txt", ChecksumMode = ChecksumMode.ENABLED });
        Ensure(head.ChecksumSHA512 == digest, $"the stored object reports ChecksumSHA512={Py.Repr(head.ChecksumSHA512)}, expected {Py.Repr(digest)}");
    }
}
