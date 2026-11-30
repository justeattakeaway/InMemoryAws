// Translated from behavioral/s3/check_put_object_body_altered_after_signing_rejected_and_nothing_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-body-altered-after-signing-rejected-and-nothing-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectBodyAlteredAfterSigningRejectedAndNothingStored
{
    private const string Check = "put-object-body-altered-after-signing-rejected-and-nothing-stored";
    private const string Mismatch = "The provided 'x-amz-content-sha256' header does not match what was computed.";
    private static readonly byte[] Signed = S3Fidelity.RepeatText("invoice 2291 | net 30 | total 1840.00 EUR\n", 8);
    private static readonly byte[] Sent = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(Signed).Replace("1840.00", "9840.00", StringComparison.Ordinal));

    /// <summary>
    /// A PutObject whose body differs from the SHA-256 it signed in x-amz-content-sha256 is refused
    /// with XAmzContentSHA256Mismatch naming both digests, and neither creates nor overwrites the key.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sig-v4-header-based-auth.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-body-altered-after-signing-rejected-and-nothing-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var swap = false;
        Dictionary<string, string>? errorMembers = null;

        // botocore's before-send.s3.PutObject handler: the request is signed, then its body swapped.
        var s3 = ctx.S3ClientBeforeSend(
            request =>
            {
                if (swap && request.Method == HttpMethod.Put)
                {
                    var original = request.Content!;
                    var rewritten = new ByteArrayContent(Sent);
                    foreach (var header in original.Headers)
                    {
                        rewritten.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }

                    request.Content = rewritten;
                }

                return Task.CompletedTask;
            },
            RequestChecksumCalculation.WHEN_REQUIRED,
            async response =>
            {
                // botocore keeps the error document's members; the .NET SDK drops them.
                if (swap && (int)response.StatusCode >= 300)
                {
                    errorMembers = S3Fidelity.XmlFields(await response.Content.ReadAsByteArrayAsync());
                }
            });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-s3sha-");

        const string key = "invoices/2291.txt";
        var signedHex = Convert.ToHexStringLower(SHA256.HashData(Signed));
        var sentHex = Convert.ToHexStringLower(SHA256.HashData(Sent));
        Ensure(Sent.Length == Signed.Length && signedHex != sentHex, "the altered body must keep its length");

        swap = true;
        var err = await S3Fidelity.ExpectError(() => s3.PutObjectAsync(Put(bucket, key)), "expected the request to be refused, it succeeded");
        swap = false;
        var got = ((int)err.StatusCode, err.Code, err.Message);
        Ensure(got == (400, "XAmzContentSHA256Mismatch", Mismatch), $"an altered body was answered {Py.Repr(got)}");
        var digests = (errorMembers?.GetValueOrDefault("ClientComputedContentSHA256"), errorMembers?.GetValueOrDefault("S3ComputedContentSHA256"));
        Ensure(
            digests == (signedHex, sentHex),
            $"the refusal must name the signed digest and the digest of the bytes received; " +
            $"expected {S3Fidelity.Repr((signedHex, sentHex))}, got {S3Fidelity.Repr(digests)}");

        var head = await S3Fidelity.ExpectError(() => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }), "expected the request to be refused, it succeeded");
        var headGot = ((int)head.StatusCode, S3Fidelity.HeadError(head).Code);
        Ensure(headGot == (404, "404"), $"the refused upload must store nothing, HeadObject answered {Py.Repr(headGot)}");

        var put = await s3.PutObjectAsync(Put(bucket, key));
        var stored = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(stored.SequenceEqual(Signed), $"the unaltered upload stored {Py.Repr(stored.Take(60).ToArray())}, expected the signed bytes");

        swap = true;
        err = await S3Fidelity.ExpectError(() => s3.PutObjectAsync(Put(bucket, key)), "expected the request to be refused, it succeeded");
        swap = false;
        got = ((int)err.StatusCode, err.Code, err.Message);
        Ensure(got == (400, "XAmzContentSHA256Mismatch", Mismatch), $"an altered overwrite was answered {Py.Repr(got)}");

        using var after = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key });
        var afterBody = await S3Fidelity.ReadBody(after);
        Ensure(
            after.ETag == put.ETag && afterBody.SequenceEqual(Signed),
            $"a refused overwrite must leave the stored object as it was; ETag {Py.Repr(after.ETag)} " +
            $"against {Py.Repr(put.ETag)}");
    }

    /// <summary>
    /// <c>s3.put_object(Bucket=bucket, Key=key, Body=_SIGNED)</c> with <c>payload_signing_enabled</c>:
    /// the whole body's SHA-256 is signed, never a chunked stream.
    /// </summary>
    private static PutObjectRequest Put(string bucket, string key) => new()
    {
        BucketName = bucket,
        Key = key,
        InputStream = new MemoryStream(Signed),
        UseChunkEncoding = false,
        DisablePayloadSigning = false,
    };
}
