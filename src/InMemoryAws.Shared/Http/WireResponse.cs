using System.Net;
using System.Security.Cryptography;

namespace InMemoryAws.Http;

/// <summary>
/// How a wire protocol answers one request, apart from the body it wrote into the host's buffer:
/// the status and the headers. The library and the server each copy it onto their own response
/// type, so neither knows any protocol's headers.
/// </summary>
internal readonly struct WireResponse
{
#if !NET
    private static readonly RandomNumberGenerator Random = RandomNumberGenerator.Create();
#endif

    public WireResponse(HttpStatusCode status, string contentType, string requestId, string? queryError = null, string? crc32 = null, bool isGzip = false)
    {
        Status = status;
        ContentType = contentType;
        RequestId = requestId;
        QueryError = queryError;
        Crc32 = crc32;
        IsGzip = isGzip;
    }

    public HttpStatusCode Status { get; }

    /// <summary>Whether the body is gzip-compressed, which <c>Content-Encoding: gzip</c> tells the client.</summary>
    public bool IsGzip { get; }

    /// <summary>The <c>Content-Type</c> of the body, with its parameters.</summary>
    public string ContentType { get; }

    /// <summary>The <c>x-amzn-RequestId</c> header, and the request id of any error document.</summary>
    public string RequestId { get; }

    /// <summary>
    /// The <c>x-amzn-query-error</c> header SQS sends with a JSON error (SQS is
    /// <c>awsQueryCompatible</c>: SDKs read the Query protocol's error code from it); null otherwise.
    /// </summary>
    public string? QueryError { get; }

    /// <summary>The <c>x-amz-crc32</c> header DynamoDB sends with every response; null for other services.</summary>
    public string? Crc32 { get; }

    /// <summary>A new request id, as AWS writes one.</summary>
    public static string NewRequestId() => Guid.NewGuid().ToString();

    /// <summary>A new DynamoDB request id: 52 upper-case letters and digits, as DynamoDB writes one.</summary>
    public static string NewDynamoDbRequestId()
    {
        const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const int Length = 52;
#if NET
        return string.Create(Length, Alphabet, static (chars, alphabet) =>
        {
            Span<byte> bytes = stackalloc byte[Length];
            RandomNumberGenerator.Fill(bytes);
            for (var i = 0; i < Length; i++)
            {
                chars[i] = alphabet[bytes[i] % alphabet.Length];
            }
        });
#else
        var bytes = new byte[Length];
        Random.GetBytes(bytes);

        var chars = new char[Length];
        for (var i = 0; i < Length; i++)
        {
            chars[i] = Alphabet[bytes[i] % Alphabet.Length];
        }

        return new string(chars);
#endif
    }
}
