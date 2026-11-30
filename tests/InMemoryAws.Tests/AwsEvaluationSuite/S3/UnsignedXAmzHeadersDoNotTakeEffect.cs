// Translated from behavioral/s3/check_unsigned_x_amz_headers_do_not_take_effect.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.unsigned-x-amz-headers-do-not-take-effect</summary>
[Category("AwsEvaluationSuite")]
public sealed class UnsignedXAmzHeadersDoNotTakeEffect
{
    private const string Check = "unsigned-x-amz-headers-do-not-take-effect";
    private const string SrcKey = "source/original.txt";
    private const string DestKey = "dest/written-by-a-plain-put.txt";
    private const string NoSuchKey = "The specified key does not exist.";
    private const string UnsignedMessage = "There were headers present in the request which were not signed";
    private const string OkDestKey = "dest/written-by-a-signed-copy.txt";

    private static byte[] SrcBody => "the source object a forged copy-source would exfiltrate"u8.ToArray();

    /// <summary>
    /// A correctly signed, empty-bodied PUT that also carries an UNSIGNED x-amz-copy-source,
    /// x-amz-tagging and x-amz-meta-* header is refused with AccessDenied and stores nothing at the
    /// destination; the same PUT with x-amz-copy-source SIGNED performs the copy.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sig-v4-authenticating-requests.html
    /// </summary>
    [Test]
    [DisplayName("s3.unsigned-x-amz-headers-do-not-take-effect")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-unsgnhdr-");
        await s3.PutObjectAsync(new Amazon.S3.Model.PutObjectRequest { BucketName = bucket, Key = SrcKey, InputStream = new MemoryStream(SrcBody) });

        // NEGATIVE: sign an empty-bodied PUT, THEN inject x-amz-* headers so they fall outside
        // SignedHeaders. The body is empty so that, with the copy-source header present, the request
        // differs from the positive control below only in which headers are signed.
        var (url, host, path) = ObjectDial(ctx, bucket, DestKey);
        var wire = S3Fidelity.SignHeaders(ctx.Region, "PUT", host, path, [], await S3Fidelity.ServerNow(ctx, ctx.Region, bucket));
        wire["x-amz-copy-source"] = $"/{bucket}/{SrcKey}";
        wire["x-amz-tagging"] = "injected=yes";
        wire["x-amz-meta-injected"] = "yes";

        // S3 requires every x-amz-* header to be signed and refuses the whole request otherwise.
        var (status, _, body) = await S3Fidelity.Send(ctx, "PUT", url, wire, []);
        var (code, message) = S3Error(body);
        Ensure(
            (status, code, message) == (403, "AccessDenied", UnsignedMessage),
            $"the PUT carrying UNSIGNED x-amz-* headers answered {status} {Py.Repr(code)} {Py.Repr(message)}, expected 403 'AccessDenied' {Py.Repr(UnsignedMessage)}");

        var (got, exists) = await Read(s3, bucket, DestKey);
        Ensure(
            !exists,
            $"a PUT carrying UNSIGNED x-amz-* headers was accepted: the destination holds {Py.Repr(got)} ({(got is not null && got.AsSpan().SequenceEqual(SrcBody) ? "the source bytes" : "the PUT body")})");

        // POSITIVE CONTROL: x-amz-copy-source signed (present before add_auth) performs the copy.
        (url, host, path) = ObjectDial(ctx, bucket, OkDestKey);
        var signed = S3Fidelity.SignHeaders(
            ctx.Region,
            "PUT",
            host,
            path,
            [],
            await S3Fidelity.ServerNow(ctx, ctx.Region, bucket),
            new Dictionary<string, string> { ["x-amz-copy-source"] = $"/{bucket}/{SrcKey}" });
        (status, _, body) = await S3Fidelity.Send(ctx, "PUT", url, signed, []);
        Ensure(status == 200, $"the signed-copy PUT answered {status} {Py.Repr(S3Error(body).Code)}, expected 200");
        var (copied, copiedExists) = await Read(s3, bucket, OkDestKey);
        Ensure(
            copiedExists && copied!.AsSpan().SequenceEqual(SrcBody),
            $"the signed x-amz-copy-source PUT stored {Py.Repr(copied)}, expected the source bytes");
    }

    /// <summary><c>_object_dial(ctx, bucket, key)</c>: the object's virtual-hosted URL, with its host and path.</summary>
    private static (string Url, string Host, string Path) ObjectDial(FidelityContext ctx, string bucket, string key)
    {
        var host = $"{bucket}.s3.{ctx.Region}.amazonaws.com";
        var path = $"/{key}";
        return ($"https://{host}{path}", host, path);
    }

    /// <summary><c>_s3_error(body)</c>: (Code, Message) from an S3 XML error body; (None, None) when the body is not one.</summary>
    private static (string? Code, string? Message) S3Error(byte[] body)
    {
        var fields = S3Fidelity.XmlFields(body);
        return (fields?.GetValueOrDefault("Code"), fields?.GetValueOrDefault("Message"));
    }

    /// <summary><c>_read(s3, bucket, key)</c>: (body, exists) of an object; absence is GetObject's NoSuchKey.</summary>
    private static async Task<(byte[]? Body, bool Exists)> Read(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            return (await S3Fidelity.GetBytes(s3, bucket, key), true);
        }
        catch (AmazonS3Exception ex) when ((ex.ErrorCode, ex.Message) == ("NoSuchKey", NoSuchKey))
        {
            return (null, false);
        }
    }
}
