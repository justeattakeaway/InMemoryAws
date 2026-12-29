using System.Globalization;
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The signed <c>aws-chunked</c> PutObject requests of the malformed-stream checks: a body cut short,
/// a decoded length that isn't the stream's, a payload hash that isn't the streaming constant.
/// </summary>
public static class S3StreamedPuts
{
    /// <summary>The <c>x-amz-content-sha256</c> value that announces a signed <c>aws-chunked</c> body.</summary>
    public const string Sentinel = "STREAMING-AWS4-HMAC-SHA256-PAYLOAD";

    /// <summary>
    /// <c>_send_chunked(ctx, bucket, key, data, ...)</c>: PUTs <paramref name="pieces"/> as signed chunks, then
    /// the signed 0-byte closing chunk unless <paramref name="closeStream"/> is false, declaring
    /// <paramref name="declaredLength"/> as the decoded length and <paramref name="contentSha256"/> as the
    /// payload hash. <c>content-encoding</c> is signed, and <c>content-length</c> too when
    /// <paramref name="signContentLength"/>. Returns (status, raw response body).
    /// </summary>
    public static async Task<(int Status, byte[] Body)> Send(
        FidelityContext ctx,
        string bucket,
        string key,
        IReadOnlyList<byte[]> pieces,
        long declaredLength,
        bool closeStream = true,
        string contentSha256 = Sentinel,
        bool signContentLength = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(pieces);
        List<byte[]> frames = closeStream ? [.. pieces, []] : [.. pieces];
        var length = frames.Sum(p => p.Length + $"{p.Length:x};chunk-signature={new string('0', 64)}\r\n\r\n".Length)
            .ToString(CultureInfo.InvariantCulture);
        var url = S3Fidelity.ObjectUrl(ctx, bucket, key);
        var now = ctx.Time.GetUtcNow().UtcDateTime;
        var extra = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["content-encoding"] = "aws-chunked",
            ["x-amz-decoded-content-length"] = declaredLength.ToString(CultureInfo.InvariantCulture),
        };
        if (signContentLength)
        {
            extra["content-length"] = length;
        }

        var (headers, previous, scope) = S3Fidelity.SignWithPayloadHash(ctx.Region, "PUT", new Uri(url).Host, "/" + key, contentSha256, now, extra);
        headers["content-length"] = length;

        using var payload = new MemoryStream();
        foreach (var piece in frames)
        {
            previous = S3Fidelity.ChunkSignature(ctx.Region, previous, S3Fidelity.AmzDate(now), scope, piece);
            payload.Write(Encoding.ASCII.GetBytes($"{piece.Length:x};chunk-signature={previous}\r\n"));
            payload.Write(piece);
            payload.Write("\r\n"u8);
        }

        Ensure(payload.Length.ToString(CultureInfo.InvariantCulture) == length, "chunk framing length miscounted");
        var (status, _, body) = await S3Fidelity.Send(ctx, "PUT", url, headers, payload.ToArray());
        return (status, body);
    }

    /// <summary><c>raw[:count]!r</c>.</summary>
    public static string Start(byte[] raw, int count) => Py.Repr(raw.Take(count).ToArray());
}
