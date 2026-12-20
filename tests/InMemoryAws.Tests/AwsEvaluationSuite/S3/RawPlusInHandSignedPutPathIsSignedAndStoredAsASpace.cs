// Translated from behavioral/s3/check_raw_plus_in_hand_signed_put_path_is_signed_and_stored_as_a_space.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.raw-plus-in-hand-signed-put-path-is-signed-and-stored-as-a-space</summary>
[Category("AwsEvaluationSuite")]
public sealed class RawPlusInHandSignedPutPathIsSignedAndStoredAsASpace
{
    private const string Check = "raw-plus-in-hand-signed-put-path-is-signed-and-stored-as-a-space";

    private static readonly (string? Code, string? Message) Mismatch =
        ("SignatureDoesNotMatch", "The request signature we calculated does not match the signature you provided. Check your key and signing method.");

    /// <summary>
    /// A raw '+' in a PutObject path is read as a space: only a signature over '%20' verifies,
    /// one over '%2B' or '+' is refused, and the key is stored with a space, path- and virtual-style.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sig-v4-header-based-auth.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-keys.html
    /// </summary>
    [Test]
    [DisplayName("s3.raw-plus-in-hand-signed-put-path-is-signed-and-stored-as-a-space")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var pathBucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rawplus-p-");
        await S3Fidelity.TagBucket(s3, pathBucket, Check);
        await Exercise(ctx, s3, pathBucket, $"s3.{ctx.Region}.amazonaws.com", $"/{pathBucket}/", "path-style");
        var vhostBucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rawplus-v-");
        await S3Fidelity.TagBucket(s3, vhostBucket, Check);
        await Exercise(ctx, s3, vhostBucket, $"{vhostBucket}.s3.{ctx.Region}.amazonaws.com", "/", "virtual-hosted-style");
    }

    /// <summary><c>_exercise</c>: the four PUTs under <paramref name="prefix"/>, graded with the keys.</summary>
    private static async Task Exercise(FidelityContext ctx, IAmazonS3 s3, string bucket, string host, string prefix, string style)
    {
        var (status, body) = await Put(ctx, host, $"{prefix}c%2Bd", $"{prefix}c%2Bd");
        Ensure(status == 200, $"{style}: c%2Bd signed as sent answered {status}: {Py.Repr(Head(body))}");
        foreach (var signedAs in new[] { "a%2Bb", "a+b" })
        {
            (status, body) = await Put(ctx, host, $"{prefix}a+b", $"{prefix}{signedAs}");
            Ensure(status == 403, $"{style}: a raw a+b signed over {Py.Repr(signedAs)} answered {status}, expected 403");
            var got = S3Fidelity.XmlFields(body) is { } fields
                ? (fields.GetValueOrDefault("Code"), fields.GetValueOrDefault("Message"))
                : throw Fail($"the refusal body is not XML: {Py.Repr(Head(body))}");
            Ensure(got == Mismatch, $"{style}: a raw a+b signed over {Py.Repr(signedAs)} answered {S3Fidelity.Repr(got)}");
            var keys = await Keys(s3, bucket);
            Ensure(
                keys.SequenceEqual(["c+d"]),
                $"{style}: after the refused a+b signed over {Py.Repr(signedAs)} the bucket lists {Py.Repr(keys)}; a refused PUT stores nothing");
        }

        (status, body) = await Put(ctx, host, $"{prefix}a+b", $"{prefix}a%20b");
        Ensure(status == 200, $"{style}: a raw a+b signed over a%20b answered {status}: {Py.Repr(Head(body))}");
        var all = await Keys(s3, bucket);
        Ensure(
            all.SequenceEqual(["a b", "c+d"]),
            $"{style}: the bucket lists {Py.Repr(all)}; expected the raw '+' stored as a space and c%2Bd as a literal '+'");
    }

    /// <summary>
    /// <c>_put</c>: (status, body) of an empty-body PUT whose request line carries <paramref name="rawPath"/>
    /// byte for byte, SigV4-signed over <paramref name="canonicalUri"/> exactly as given.
    /// </summary>
    private static async Task<(int Status, byte[] Body)> Put(FidelityContext ctx, string host, string rawPath, string canonicalUri)
    {
        var stamp = S3Fidelity.AmzDate(ctx.Time.GetUtcNow().UtcDateTime);
        var headers = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = host,
            ["x-amz-content-sha256"] = S3Fidelity.EmptySha256,
            ["x-amz-date"] = stamp,
        };
        var names = string.Join(";", headers.Keys);
        var canonical = string.Join(
            "\n",
            "PUT",
            canonicalUri,
            string.Empty,
            string.Concat(headers.Select(h => $"{h.Key}:{h.Value}\n")),
            names,
            S3Fidelity.EmptySha256);
        var scope = $"{stamp[..8]}/{ctx.Region}/s3/aws4_request";
        var toSign = string.Join("\n", "AWS4-HMAC-SHA256", stamp, scope, S3Fidelity.Sha256Hex(Encoding.UTF8.GetBytes(canonical)));
        var signature = S3Fidelity.HmacHex(S3Fidelity.SigningKey(S3Fidelity.SecretKey, stamp[..8], ctx.Region), toSign);
        var send = new Dictionary<string, string>(headers, StringComparer.Ordinal)
        {
            ["authorization"] = $"AWS4-HMAC-SHA256 Credential={S3Fidelity.AccessKey}/{scope}, SignedHeaders={names}, Signature={signature}",
            ["content-length"] = "0",
        };
        var (status, _, body) = await S3Fidelity.Send(ctx, "PUT", $"https://{host}{rawPath}", send);
        return (status, body);
    }

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();

    private static byte[] Head(byte[] body) => body.Length > 200 ? body[..200] : body;
}
