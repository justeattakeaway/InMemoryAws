using System.Globalization;
using System.Text;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the signed streaming PUT ports share: an <c>aws-chunked</c> body cut at a size of the check's
/// choosing, sent with the content codings, decoded length and chunk signatures the check wants.
/// </summary>
public static class S3StreamPuts
{
    private const string Streaming = "STREAMING-AWS4-HMAC-SHA256-PAYLOAD";

    /// <summary>
    /// <c>_stream_put(ctx, bucket, key, data, coding, piece=8192, declared=None)</c>: sends
    /// <paramref name="data"/> as signed <c>aws-chunked</c> pieces, every header signed; returns the
    /// status and the response body. <paramref name="coding"/> is the <c>Content-Encoding</c> (none when
    /// null) and <paramref name="declared"/> the <c>x-amz-decoded-content-length</c> (the data's length
    /// when null). With <paramref name="spoilLastDataChunk"/> the last data chunk is signed over other
    /// bytes, so every earlier chunk is valid and only the tail fails.
    /// </summary>
    public static async Task<(int Status, byte[] Body)> Put(
        FidelityContext ctx,
        string bucket,
        string key,
        byte[] data,
        string? coding,
        int piece = 8192,
        int? declared = null,
        string? contentType = "application/octet-stream",
        bool spoilLastDataChunk = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(data);
        var url = S3Fidelity.ObjectUrl(ctx, bucket, key);
        List<byte[]> pieces = [.. S3Fidelity.Chunks(data, piece), []];
        var framing = pieces.Sum(p => $"{p.Length:x};chunk-signature=".Length + 64 + 4 + p.Length);
        var extra = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["content-length"] = framing.ToString(CultureInfo.InvariantCulture),
            ["x-amz-decoded-content-length"] = (declared ?? data.Length).ToString(CultureInfo.InvariantCulture),
        };
        if (contentType is not null)
        {
            extra["content-type"] = contentType;
        }

        if (coding is not null)
        {
            extra["content-encoding"] = coding;
        }

        var now = ctx.Time.GetUtcNow().UtcDateTime;
        var (headers, previous, scope) = S3Fidelity.SignWithPayloadHash(ctx.Region, "PUT", new Uri(url).Host, "/" + key, Streaming, now, extra);
        using var framed = new MemoryStream();
        for (var index = 0; index < pieces.Count; index++)
        {
            var signedOver = pieces[index];
            if (spoilLastDataChunk && pieces.Count >= 2 && index == pieces.Count - 2)
            {
                signedOver = [.. signedOver.Reverse()];
            }

            previous = S3Fidelity.ChunkSignature(ctx.Region, previous, S3Fidelity.AmzDate(now), scope, signedOver);
            framed.Write(Encoding.ASCII.GetBytes($"{pieces[index].Length:x};chunk-signature={previous}\r\n"));
            framed.Write(pieces[index]);
            framed.Write("\r\n"u8);
        }

        var body = framed.ToArray();
        FidelityAssert.Ensure(body.Length == framing, $"framed body is {body.Length} bytes, declared {framing}");
        var (status, _, answer) = await S3Fidelity.Send(ctx, "PUT", url, headers, body);
        return (status, answer);
    }

    /// <summary><c>bytes((i * factor + offset) % modulus for i in range(size))</c>.</summary>
    public static byte[] Ramp(int size, int factor, int offset, int modulus) =>
        [.. Enumerable.Range(0, size).Select(i => (byte)(((i * factor) + offset) % modulus))];

    /// <summary><c>raw[:length]!r</c>: the start of a response body.</summary>
    public static string Start(byte[] body, int length)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Py.Repr(body[..Math.Min(length, body.Length)]);
    }

    /// <summary><c>_xml_error(raw)!r</c>: the code and message of an error document, for a failure message.</summary>
    public static string Error(byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body.Length == 0 || body[0] != '<' ? $"(None, {Start(body, 200)})" : S3Fidelity.Repr(S3Fidelity.XmlCodeMessage(body));
    }
}
