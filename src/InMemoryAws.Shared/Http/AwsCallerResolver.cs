using System.Net;
using InMemoryAws.Iam;

namespace InMemoryAws.Http;

/// <summary>
/// Decides who a request is made as, from the access key it was signed with. This is the only place that
/// decision is made:
/// <list type="bullet">
/// <item>a key the cloud issued (<c>CreateAccessKey</c>, or STS's temporary credentials) is its user or
/// session, whose policies are enforced. Its signature must be right, and it must still work;</item>
/// <item>any other key, or none, is the root user of the cloud's account, who may do anything. Tests and
/// applications sign with whatever credentials they have, and the cloud can't know what those may do. Only the
/// signatures of the keys in <see cref="InMemoryAwsCloud.SecretAccessKeys"/> are checked.</item>
/// </list>
/// </summary>
internal static class AwsCallerResolver
{
    /// <summary>Who made <paramref name="request"/>; refuses one signed with an issued key that is wrong or no longer works.</summary>
    /// <param name="cloud">The cloud the request is for.</param>
    /// <param name="request">The request.</param>
    /// <param name="nameOnly">
    /// Whether the request only asks who its caller is, which STS answers for the credentials of a role or
    /// user that has since been deleted too. Nothing else accepts them.
    /// </param>
    public static AwsCaller Resolve(InMemoryAwsCloud cloud, AwsSignedRequest request, bool nameOnly = false)
    {
        var region = request.Region ?? cloud.CurrentRegion;
        var signature = SignatureOf(request);
        if (signature is null || !cloud.Iam.Issued(signature.AccessKeyId))
        {
            if (signature is not null && cloud.SecretAccessKeys?.TryGetValue(signature.AccessKeyId, out var secret) == true)
            {
                Verify(request, signature, secret);
            }

            return AwsCaller.Root(cloud.CurrentAccountId, request.SourceIp, region);
        }

        lock (cloud.Iam.Gate)
        {
            var store = cloud.Iam;
            if (store.AccessKeys.TryGetValue(signature.AccessKeyId, out var key))
            {
                if (!key.IsActive || !store.Exists(key.User))
                {
                    throw Refused("InvalidClientTokenId", InvalidTokenMessage + ".");
                }

                Verify(request, signature, key.Secret);
                key.LastUsed = store.Now;
                key.LastUsedRegion = region;
                key.LastUsedService = signature.Service;
                return AwsCaller.Of(cloud.CurrentAccountId, key.User, request.SourceIp, region);
            }

            if (!store.Sessions.TryGetValue(signature.AccessKeyId, out var session)
                || (!nameOnly && session.Principal is { } principal && !store.Exists(principal))
                || !string.Equals(signature.SecurityToken, session.Token, StringComparison.Ordinal))
            {
                throw InvalidToken();
            }

            if (session.Expiration <= store.Now)
            {
                throw Refused("ExpiredToken", "The security token included in the request is expired");
            }

            Verify(request, signature, session.Secret);
            if (session.Principal is IamRole role)
            {
                role.LastUsed = store.Now;
                role.LastUsedRegion = region;
            }

            return AwsCaller.Of(cloud.CurrentAccountId, session, request.SourceIp, region);
        }
    }

    /// <summary>AWS ends it with a period for a long-term access key, and without one for temporary credentials.</summary>
    private const string InvalidTokenMessage = "The security token included in the request is invalid";

    private static AwsServiceException InvalidToken() =>
        Refused("InvalidClientTokenId", InvalidTokenMessage);

    private static AwsServiceException Refused(string code, string message) =>
        new(message) { ErrorCode = code, StatusCode = HttpStatusCode.Forbidden };

    /// <summary>
    /// Checks a signature made with <paramref name="secret"/>. The request's time isn't checked: a cloud on a
    /// test's clock would refuse every client on the real one.
    /// </summary>
    private static void Verify(AwsSignedRequest request, Signature signature, string secret)
    {
        var headers = new StringBuilder();
        foreach (var name in signature.SignedHeaders.Split(';'))
        {
            headers.Append(name).Append(':').Append(SigV4.CollapseSpaces((request.Header(name) ?? string.Empty).Trim())).Append('\n');
        }

        var payload = SigV4.HexSha256(request.Body.Span);
        var query = SigV4.CanonicalQuery(request.Query, signature.IsPresigned);
        var canonical = string.Join("\n", request.Method, SigV4.UriEncode(request.Path, keepSlash: true), query, headers, signature.SignedHeaders, payload);
        var scope = $"{signature.Date}/{signature.Region}/{signature.Service}/aws4_request";
        var toSign = string.Join("\n", SigV4.Algorithm, signature.Time, scope, SigV4.HexSha256(SigV4.CanonicalBytes(canonical)));
        var key = SigV4.SigningKey(secret, signature.Date, signature.Region, signature.Service);
        if (!string.Equals(S3.S3Checksums.Hex(SigV4.Hmac(key, toSign)), signature.Value, StringComparison.OrdinalIgnoreCase))
        {
            throw Refused(
                "SignatureDoesNotMatch",
                "The request signature we calculated does not match the signature you provided. Check your AWS Secret Access Key and signing method. Consult the service documentation for details.");
        }
    }

    /// <summary>The request's SigV4 signature, from its <c>Authorization</c> header or a presigned URL; null when it has none.</summary>
    private static Signature? SignatureOf(AwsSignedRequest request)
    {
        string? credential, signedHeaders, value, time, token;
        var presigned = false;
        if (request.Header("Authorization") is { } authorization && authorization.StartsWith(SigV4.Algorithm + " ", StringComparison.Ordinal))
        {
            (credential, signedHeaders, value) = SigV4.ParseAuthorization(authorization);
            time = request.Header("X-Amz-Date");
            token = request.Header("X-Amz-Security-Token");
        }
        else if (request.Query.Contains("X-Amz-Credential=", StringComparison.Ordinal))
        {
            var query = QueryStringParser.Parse(Encoding.UTF8.GetBytes(request.Query));
            presigned = true;
            query.TryGetValue("X-Amz-Credential", out credential);
            query.TryGetValue("X-Amz-SignedHeaders", out signedHeaders);
            query.TryGetValue("X-Amz-Signature", out value);
            query.TryGetValue("X-Amz-Date", out time);
            query.TryGetValue("X-Amz-Security-Token", out token);
        }
        else
        {
            return null;
        }

        return credential?.Split('/') is { Length: 5 } scope
            ? new Signature(scope[0], scope[1], scope[2], scope[3], signedHeaders ?? string.Empty, value ?? string.Empty, time ?? string.Empty, token, presigned)
            : null;
    }

    private sealed record Signature(
        string AccessKeyId,
        string Date,
        string Region,
        string Service,
        string SignedHeaders,
        string Value,
        string Time,
        string? SecurityToken,
        bool IsPresigned);
}
