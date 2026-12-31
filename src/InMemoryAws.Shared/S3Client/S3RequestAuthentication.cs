using System.Globalization;
using System.Net;
using System.Text;
using InMemoryAws.Http;
using InMemoryAws.Iam;

namespace InMemoryAws.S3;

/// <summary>
/// What S3 checks about a request before it looks at what the request asks for: its transport and
/// streaming headers, and, for a request signed by an access key whose secret the cloud knows
/// (<see cref="InMemoryAwsCloud.SecretAccessKeys"/>, or its IAM and STS), its SigV4 or SigV2 signature, its time
/// (SigV4 only), a presigned URL's expiry, and each chunk signature of a streamed upload.
/// </summary>
/// <remarks>
/// Runs before the <c>aws-chunked</c> body is decoded, on the request exactly as it was sent. A request
/// signed by an access key the cloud doesn't know (unless enforcement is <see cref="IamEnforcement.Strict"/>), or not signed at all, is served
/// without these checks, so tests and applications can sign with any credentials. The trailer signature of a signed
/// streaming upload (<c>STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER</c>) is not checked. Nor is the time of a
/// request signed with a key the cloud's IAM or STS issued: a cloud on a test's clock would refuse every client on
/// the real one.
/// </remarks>
internal static class S3RequestAuthentication
{
    /// <summary>How far a request's time may be from the cloud's clock: 15 minutes, as S3 allows.</summary>
    public const int MaxAllowedSkewMilliseconds = 900_000;

    /// <summary>The longest a presigned URL may last: one week.</summary>
    public const int MaxPresignedExpirySeconds = 604_800;

    private const string Algorithm = SigV4.Algorithm;

    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private const string SignatureMismatchMessage =
        "The request signature we calculated does not match the signature you provided. Check your key and signing method.";

    /// <summary>
    /// Checks <paramref name="request"/>; refuses it with the <see cref="S3Exception"/> S3 answers. Returns what its
    /// caller may do when it is signed with a key the cloud issued, and null for any other.
    /// </summary>
    public static CallerAccess? Check(S3WireRequest request, InMemoryAwsCloud cloud)
    {
        CheckSseCustomerTransport(request);
        CheckPayloadHash(request);
        CheckStreamingHeaders(request);
        var now = cloud.TimeProvider.GetUtcNow().UtcDateTime;
        if (request.Query("X-Amz-Algorithm") is not null || request.Query("X-Amz-Credential") is not null)
        {
            return CheckPresigned(request, cloud, now);
        }

        var authorization = request.Header("Authorization");
        if (authorization?.StartsWith(Algorithm + " ", StringComparison.Ordinal) == true)
        {
            return CheckAuthorizationHeader(request, cloud, authorization, now);
        }

        if (SigV2.ParseAuthorization(authorization) is { } header)
        {
            return CheckSigV2(request, cloud, header.AccessKeyId, header.Signature, request.Header("x-amz-security-token"), expires: null);
        }

        return request.Query("AWSAccessKeyId") is { } accessKey
            ? CheckPresignedV2(request, cloud, accessKey, now)
            : null;
    }

    /// <summary>
    /// The secret of the access key a SigV4 credential (<c>AKID/date/region/service/aws4_request</c>)
    /// names, the credential's parts, and what its caller may do if the cloud issued the key; null when the
    /// credential is malformed or the cloud doesn't know the key. Refuses the keys <see cref="KnownKey"/> does.
    /// </summary>
    public static Credential? KnownCredential(InMemoryAwsCloud cloud, S3WireRequest request, string? credential, string? securityToken) =>
        credential?.Split('/') is { Length: 5 } parts && parts[4] == "aws4_request"
            ? KnownKey(cloud, request, new Credential(string.Empty, parts[0], parts[1], parts[2], parts[3], Access: null), securityToken)
            : null;

    /// <summary>As <see cref="KnownCredential"/>, for the access key a SigV2 request or form names, which says nothing else.</summary>
    public static Credential? KnownSigV2Key(InMemoryAwsCloud cloud, S3WireRequest request, string accessKey, string? securityToken) =>
        KnownKey(cloud, request, new Credential(string.Empty, accessKey, string.Empty, request.Region ?? cloud.CurrentRegion, "s3", Access: null), securityToken);

    /// <summary>
    /// The credential with its key's secret and what its caller may do; null when the cloud doesn't know the key.
    /// Refuses an issued key that no longer works, and, under <see cref="IamEnforcement.Strict"/>, one it doesn't know.
    /// </summary>
    private static Credential? KnownKey(InMemoryAwsCloud cloud, S3WireRequest request, Credential named, string? securityToken)
    {
        var accessKey = named.AccessKey;
        if (request.Call is { } call)
        {
            // Unless its caller turns out to be known.
            call.Principal = accessKey;
        }

        try
        {
            if (cloud.HasIssuedCredentials && AwsCallerResolver.Identify(cloud, accessKey, securityToken, named.Region, request.SourceIp) is { } issued)
            {
                return named with { Secret = issued.Secret, Access = new CallerAccess(cloud, issued.Caller, request.Call) };
            }
        }
        catch (AwsCredentialsException refused)
        {
            throw refused.Fault switch
            {
                AwsCredentialsFault.Expired => new S3Exception("ExpiredToken", "The provided token has expired.", HttpStatusCode.BadRequest),
                AwsCredentialsFault.InvalidToken =>
                    new S3Exception("InvalidToken", "The provided token is malformed or otherwise invalid.", HttpStatusCode.BadRequest),
                _ => InvalidAccessKeyId(accessKey),
            };
        }

        if (cloud.SecretAccessKeys is { } secrets && secrets.TryGetValue(accessKey, out var secret))
        {
            return named with { Secret = secret };
        }

        return !IsExpressSession(cloud, request, accessKey) && AwsCallerResolver.Refuses(cloud, accessKey, request.Call) ? throw InvalidAccessKeyId(accessKey) : null;
    }

    /// <summary>
    /// Whether CreateSession gave out the key, and the request is one whose session the operation checks: it names
    /// its session, is to a directory bucket, and isn't for another session. Anywhere else the key is unknown.
    /// </summary>
    private static bool IsExpressSession(InMemoryAwsCloud cloud, S3WireRequest request, string accessKey)
    {
        if (request.ExpressSessionToken is null
            || request.Bucket?.EndsWith("--x-s3", StringComparison.Ordinal) != true
            || request.HasQuery("session"))
        {
            return false;
        }

        lock (cloud.S3.Gate)
        {
            return cloud.S3.ExpressAccessKeys.Contains(accessKey);
        }
    }

    private static S3Exception InvalidAccessKeyId(string accessKey) => new(
        "InvalidAccessKeyId",
        "The AWS Access Key Id you provided does not exist in our records.",
        HttpStatusCode.Forbidden,
        ("AWSAccessKeyId", accessKey));

    /// <summary>A credential whose secret the cloud knows, and what its caller may do (null for the root user).</summary>
    public sealed record Credential(string Secret, string AccessKey, string Date, string Region, string Service, CallerAccess? Access);

    /// <summary>
    /// A signature missing one of its parts isn't checked, but credentials written so must not make the holder of
    /// an issued key the root user.
    /// </summary>
    private static CallerAccess? Unreadable(Credential known) => known.Access is null ? null : throw S3Errors.AccessDenied();

    /// <summary>What the caller of a request whose signature is right may do.</summary>
    private static CallerAccess? Accepted(InMemoryAwsCloud cloud, Credential known)
    {
        if (known.Access is { } access)
        {
            AwsCallerResolver.NoteUse(cloud, access.Caller, known.AccessKey, known.Service);
        }

        return known.Access;
    }

    /// <summary>
    /// SSE-C sends the customer's key, so S3 refuses any request carrying one over plain HTTP, whatever
    /// the bucket's policy says.
    /// </summary>
    private static void CheckSseCustomerTransport(S3WireRequest request)
    {
        if (!request.SecureTransport
            && (request.Header("x-amz-server-side-encryption-customer-algorithm") is not null
                || request.Header("x-amz-server-side-encryption-customer-key") is not null
                || request.Header("x-amz-copy-source-server-side-encryption-customer-algorithm") is not null))
        {
            throw new S3Exception(
                "InvalidArgument",
                "Requests specifying Server Side Encryption with Customer provided keys must be made over a secure connection.",
                HttpStatusCode.BadRequest);
        }
    }

    /// <summary>
    /// <c>x-amz-content-sha256</c> is the body's SHA-256, or a constant saying why it isn't given: an
    /// unsigned payload, or one signed chunk by chunk.
    /// </summary>
    private static void CheckPayloadHash(S3WireRequest request)
    {
        if (request.Header("x-amz-content-sha256") is { } sha
            && sha is not ("UNSIGNED-PAYLOAD" or "STREAMING-UNSIGNED-PAYLOAD-TRAILER"
                or "STREAMING-AWS4-HMAC-SHA256-PAYLOAD" or "STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER"
                or "STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD" or "STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD-TRAILER")
            && !(sha.Length == 64 && IsHex(sha)))
        {
            throw S3Errors.InvalidArgument(
                "x-amz-content-sha256 must be UNSIGNED-PAYLOAD, STREAMING-UNSIGNED-PAYLOAD-TRAILER, STREAMING-AWS4-HMAC-SHA256-PAYLOAD, " +
                "STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER, STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD, " +
                "STREAMING-AWS4-ECDSA-P256-SHA256-PAYLOAD-TRAILER or a valid sha256 value.",
                "x-amz-content-sha256",
                sha);
        }
    }

    /// <summary>
    /// A streamed (<c>aws-chunked</c>) upload must say how long its decoded body is, and its trailing
    /// headers must be the ones <c>x-amz-trailer</c> declared.
    /// </summary>
    private static void CheckStreamingHeaders(S3WireRequest request)
    {
        var sha = request.Header("x-amz-content-sha256");
        if (sha is null || !sha.StartsWith("STREAMING-", StringComparison.Ordinal) || request.Body.Length == 0)
        {
            return;
        }

        if (request.Header("x-amz-decoded-content-length") is null)
        {
            throw new S3Exception("MissingContentLength", "You must provide the Content-Length HTTP header.", HttpStatusCode.LengthRequired);
        }

        if (request.Header("x-amz-trailer") is not { } declared || ParseChunks(request.Body.Span) is not { } body)
        {
            return;
        }

        var allowed = new HashSet<string>(declared.Split(',').Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase)
        {
            "x-amz-trailer-signature",
        };
        if (body.Trailers.Exists(t => !allowed.Contains(t)))
        {
            throw new S3Exception(
                "MalformedTrailerError",
                "The request contained trailing data that was not well-formed or did not conform to our published schema.",
                HttpStatusCode.BadRequest);
        }
    }

    /// <summary>
    /// A request signed in its <c>Authorization</c> header: its time must be within 15 minutes of the
    /// cloud's clock, its signature must match, and so must a hashed payload and each chunk signature.
    /// </summary>
    private static CallerAccess? CheckAuthorizationHeader(S3WireRequest request, InMemoryAwsCloud cloud, string authorization, DateTime now)
    {
        var (credential, signedHeaders, signature) = SigV4.ParseAuthorization(authorization);
        if (KnownCredential(cloud, request, credential, request.Header("x-amz-security-token")) is not { } known)
        {
            return null;
        }

        var amzDate = request.Header("x-amz-date");
        if (signedHeaders is null || signature is null || amzDate is null || !SigV4.TryParseAmzDate(amzDate, out var requestTime))
        {
            return Unreadable(known);
        }

        if (known.Access is null && Math.Abs((requestTime - now).TotalMilliseconds) > MaxAllowedSkewMilliseconds)
        {
            throw new S3Exception(
                "RequestTimeTooSkewed",
                "The difference between the request time and the current time is too large.",
                HttpStatusCode.Forbidden,
                ("RequestTime", amzDate),
                ("ServerTime", FormatIso(now)),
                ("MaxAllowedSkewMilliseconds", MaxAllowedSkewMilliseconds.ToString(CultureInfo.InvariantCulture)));
        }

        var payloadHash = request.Header("x-amz-content-sha256") ?? SigV4.HexSha256(request.Body.Span);
        var scope = $"{known.Date}/{known.Region}/{known.Service}/aws4_request";
        var key = SigV4.SigningKey(known.Secret, known.Date, known.Region, known.Service);
        VerifySignature(request, known.AccessKey, key, amzDate, scope, signedHeaders, signature, payloadHash, presigned: false);
        RefuseUnsignedAmzHeaders(request, signedHeaders);

        if (payloadHash.Length == 64 && IsHex(payloadHash))
        {
            var computed = SigV4.HexSha256(request.Body.Span);
            if (!string.Equals(computed, payloadHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new S3Exception(
                    "XAmzContentSHA256Mismatch",
                    "The provided 'x-amz-content-sha256' header does not match what was computed.",
                    HttpStatusCode.BadRequest,
                    ("ClientComputedContentSHA256", payloadHash),
                    ("S3ComputedContentSHA256", computed));
            }
        }
        else if (payloadHash.StartsWith("STREAMING-AWS4-HMAC-SHA256-PAYLOAD", StringComparison.Ordinal))
        {
            VerifyChunkSignatures(request, known.AccessKey, key, amzDate, scope, signature);
        }

        return Accepted(cloud, known);
    }

    /// <summary>
    /// A presigned URL: its expiry may be at most a week; it must not have expired on the cloud's
    /// clock; and its signature must match.
    /// </summary>
    private static CallerAccess? CheckPresigned(S3WireRequest request, InMemoryAwsCloud cloud, DateTime now)
    {
        var expiresText = request.Query("X-Amz-Expires");
        int? expires = int.TryParse(expiresText, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
        if (expires > MaxPresignedExpirySeconds)
        {
            throw new S3Exception(
                "AuthorizationQueryParametersError",
                $"X-Amz-Expires must be less than a week (in seconds); that is, the given X-Amz-Expires must be less than {MaxPresignedExpirySeconds} seconds",
                HttpStatusCode.BadRequest);
        }

        if (KnownCredential(cloud, request, request.Query("X-Amz-Credential"), request.Query("X-Amz-Security-Token")) is not { } known)
        {
            return null;
        }

        if (request.Query("X-Amz-Algorithm") != Algorithm
            || request.Query("X-Amz-Date") is not { } amzDate
            || !SigV4.TryParseAmzDate(amzDate, out var signedAt)
            || request.Query("X-Amz-SignedHeaders") is not { } signedHeaders
            || request.Query("X-Amz-Signature") is not { } signature
            || expires is not { } lifetime)
        {
            return Unreadable(known);
        }

        var expiry = signedAt.AddSeconds(lifetime);
        if (now > expiry)
        {
            throw new S3Exception(
                "AccessDenied",
                "Request has expired",
                HttpStatusCode.Forbidden,
                ("X-Amz-Expires", expiresText),
                ("Expires", FormatIso(expiry)),
                ("ServerTime", FormatIso(now)));
        }

        var scope = $"{known.Date}/{known.Region}/{known.Service}/aws4_request";
        var key = SigV4.SigningKey(known.Secret, known.Date, known.Region, known.Service);
        var payloadHash = request.Query("X-Amz-Content-Sha256") ?? "UNSIGNED-PAYLOAD";
        VerifySignature(request, known.AccessKey, key, amzDate, scope, signedHeaders, signature, payloadHash, presigned: true);
        RefuseUnsignedAmzHeaders(request, signedHeaders);
        return Accepted(cloud, known);
    }

    /// <summary>A URL presigned with SigV2: it must not have expired on the cloud's clock, and its signature must match.</summary>
    private static CallerAccess? CheckPresignedV2(S3WireRequest request, InMemoryAwsCloud cloud, string accessKey, DateTime now)
    {
        var expires = request.Query("Expires") ?? string.Empty;
        var access = CheckSigV2(request, cloud, accessKey, request.Query("Signature") ?? string.Empty, request.Query("x-amz-security-token"), expires);
        if (access is null && cloud.SecretAccessKeys?.ContainsKey(accessKey) != true)
        {
            return null;
        }

        if (!long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var expiry))
        {
            return access is null ? null : throw S3Errors.AccessDenied();
        }

        return new DateTimeOffset(now).ToUnixTimeSeconds() <= expiry
            ? access
            : throw new S3Exception(
                "AccessDenied",
                "Request has expired",
                HttpStatusCode.Forbidden,
                ("Expires", FormatIso(DateTimeOffset.FromUnixTimeSeconds(expiry).UtcDateTime)),
                ("ServerTime", FormatIso(now)));
    }

    /// <summary>
    /// Recomputes the request's signature and refuses a mismatch with <c>SignatureDoesNotMatch</c>,
    /// which names the string to sign and the canonical request S3 computed. The path is tried as sent
    /// and as SigV4 encodes it, since clients differ in what they leave unescaped.
    /// </summary>
    private static void VerifySignature(
        S3WireRequest request,
        string accessKey,
        byte[] signingKey,
        string amzDate,
        string scope,
        string signedHeaders,
        string signature,
        string payloadHash,
        bool presigned)
    {
        var query = SigV4.CanonicalQuery(request.RawQuery, presigned);
        var headers = CanonicalHeaders(request, signedHeaders);
        string? lastCanonical = null, lastStringToSign = null;
        // A raw '+' is a space to S3, so a path holding one verifies only as encoded from its decoding.
        var asDecoded = SigV4.UriEncode(S3Addressing.PathDecode(request.RawPath), keepSlash: true);
        var paths = request.RawPath.Contains('+', StringComparison.Ordinal) ? new[] { asDecoded } : new[] { asDecoded, request.RawPath };
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            var canonical = string.Join("\n", request.Method, path, query, headers, signedHeaders, payloadHash);
            var stringToSign = string.Join("\n", Algorithm, amzDate, scope, SigV4.HexSha256(SigV4.CanonicalBytes(canonical)));
            if (string.Equals(S3Checksums.Hex(SigV4.Hmac(signingKey, stringToSign)), signature, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            lastCanonical ??= canonical;
            lastStringToSign ??= stringToSign;
        }

        throw SignatureDoesNotMatch(accessKey, lastStringToSign!, signature, lastCanonical);
    }

    /// <summary>
    /// Follows the chain of chunk signatures of a <c>STREAMING-AWS4-HMAC-SHA256-PAYLOAD</c> body, each
    /// signing the previous signature and its own chunk's bytes, from the seed signature of the
    /// headers to the final zero-length chunk.
    /// </summary>
    private static void VerifyChunkSignatures(S3WireRequest request, string accessKey, byte[] signingKey, string amzDate, string scope, string seedSignature)
    {
        var body = request.Body.Span;
        if (ParseChunks(body) is not { } parsed)
        {
            return;
        }

        var previous = seedSignature;
        foreach (var chunk in parsed.Chunks)
        {
            var stringToSign = string.Join(
                "\n",
                "AWS4-HMAC-SHA256-PAYLOAD",
                amzDate,
                scope,
                previous,
                EmptySha256,
                SigV4.HexSha256(body.Slice(chunk.Offset, chunk.Length)));
            var expected = S3Checksums.Hex(SigV4.Hmac(signingKey, stringToSign));
            if (chunk.Signature is null || !string.Equals(expected, chunk.Signature, StringComparison.OrdinalIgnoreCase))
            {
                throw SignatureDoesNotMatch(accessKey, stringToSign, chunk.Signature ?? string.Empty, null);
            }

            previous = expected;
        }
    }

    /// <summary>A request signed with SigV2, whose signature must match.</summary>
    private static CallerAccess? CheckSigV2(
        S3WireRequest request, InMemoryAwsCloud cloud, string accessKey, string signature, string? securityToken, string? expires)
    {
        if (KnownSigV2Key(cloud, request, accessKey, securityToken) is not { } known)
        {
            return null;
        }

        if (signature.Length == 0)
        {
            return Unreadable(known);
        }

        // A client may have signed the path before HttpClient, say, rewrote its escapes.
        var paths = new[] { request.RawPath, SigV4.UriEncode(S3Addressing.PathDecode(request.RawPath), keepSlash: true) };
        var toSign = paths.Select(path => SigV2.StringToSign(request, path, expires)).ToList();
        return toSign.Exists(text => string.Equals(SigV2.Sign(known.Secret, text), signature, StringComparison.Ordinal))
            ? Accepted(cloud, known)
            : throw SignatureDoesNotMatch(accessKey, toSign[0], signature, null);
    }

    private static S3Exception SignatureDoesNotMatch(string accessKey, string stringToSign, string signature, string? canonicalRequest)
    {
        var details = new List<(string, string?)>
        {
            ("AWSAccessKeyId", accessKey),
            ("StringToSign", stringToSign),
            ("SignatureProvided", signature),
            ("StringToSignBytes", HexBytes(stringToSign)),
        };
        if (canonicalRequest is not null)
        {
            details.Add(("CanonicalRequest", canonicalRequest));
            details.Add(("CanonicalRequestBytes", HexBytes(canonicalRequest)));
        }

        return new S3Exception("SignatureDoesNotMatch", SignatureMismatchMessage, HttpStatusCode.Forbidden, [.. details]);
    }

    /// <summary>The signed headers in SigV4's canonical form: <c>name:value</c> lines, values trimmed and spaces collapsed.</summary>
    /// <summary>
    /// S3 requires every <c>x-amz-*</c> header of a signed request (in its <c>Authorization</c> header or
    /// a presigned URL) to be signed: one left out of <c>SignedHeaders</c> refuses the whole request, so it
    /// can't take effect. The refusal names it in <c>HeadersNotSigned</c>.
    /// </summary>
    private static void RefuseUnsignedAmzHeaders(S3WireRequest request, string signedHeaders)
    {
        var signed = new HashSet<string>(signedHeaders.Split(';'), StringComparer.OrdinalIgnoreCase);
        foreach (var name in request.Headers.Keys)
        {
            if (name.StartsWith("x-amz-", StringComparison.OrdinalIgnoreCase) && !signed.Contains(name))
            {
#pragma warning disable CA1308 // S3 names the header in lower case.
                throw new S3Exception(
                    "AccessDenied",
                    "There were headers present in the request which were not signed",
                    HttpStatusCode.Forbidden,
                    ("HeadersNotSigned", name.ToLowerInvariant()));
#pragma warning restore CA1308
            }
        }
    }

    private static string CanonicalHeaders(S3WireRequest request, string signedHeaders)
    {
        var text = new StringBuilder();
        foreach (var name in signedHeaders.Split(';'))
        {
            var value = request.Header(name) ?? (name == "host" ? request.Host : string.Empty);
            text.Append(name).Append(':').Append(SigV4.CollapseSpaces(value.Trim())).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>One chunk of an <c>aws-chunked</c> body: where its data is, and its signature, if any.</summary>
    private readonly record struct Chunk(int Offset, int Length, string? Signature);

    /// <summary>The chunks of an <c>aws-chunked</c> body (the final zero-length one included) and the names of its trailing headers; null when it is malformed.</summary>
    private static (List<Chunk> Chunks, List<string> Trailers)? ParseChunks(ReadOnlySpan<byte> body)
    {
        var chunks = new List<Chunk>();
        var position = 0;
        while (true)
        {
            var lineEnd = IndexOfCrLf(body, position);
            if (lineEnd < 0)
            {
                return null;
            }

            var header = Encoding.ASCII.GetString(body.Slice(position, lineEnd - position).ToArray());
            var semicolon = header.IndexOf(';', StringComparison.Ordinal);
            var sizeText = (semicolon < 0 ? header : header.Substring(0, semicolon)).Trim();
            if (!int.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) || size < 0)
            {
                return null;
            }

            string? signature = null;
            if (semicolon >= 0)
            {
                var extension = header.Substring(semicolon + 1).Trim();
                const string prefix = "chunk-signature=";
                if (extension.StartsWith(prefix, StringComparison.Ordinal))
                {
                    signature = extension.Substring(prefix.Length);
                }
            }

            position = lineEnd + 2;
            if (position + size > body.Length)
            {
                return null;
            }

            chunks.Add(new Chunk(position, size, signature));
            if (size == 0)
            {
                break;
            }

            position += size;
            if (position + 2 <= body.Length && body[position] == '\r' && body[position + 1] == '\n')
            {
                position += 2;
            }
        }

        var trailers = new List<string>();
        while (position < body.Length)
        {
            var lineEnd = IndexOfCrLf(body, position);
            var line = Encoding.ASCII.GetString(body.Slice(position, (lineEnd < 0 ? body.Length : lineEnd) - position).ToArray());
            position = lineEnd < 0 ? body.Length : lineEnd + 2;
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                trailers.Add(line.Substring(0, colon).Trim());
            }
        }

        return (chunks, trailers);
    }

    private static int IndexOfCrLf(ReadOnlySpan<byte> body, int start)
    {
        for (var i = start; i + 1 < body.Length; i++)
        {
            if (body[i] == '\r' && body[i + 1] == '\n')
            {
                return i;
            }
        }

        return -1;
    }

    private static string FormatIso(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string HexBytes(string text) =>
        string.Join(" ", Encoding.UTF8.GetBytes(text).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    private static bool IsHex(string text) => text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'));
}
