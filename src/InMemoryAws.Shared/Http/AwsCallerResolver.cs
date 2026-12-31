using System.Net;
using InMemoryAws.Iam;

namespace InMemoryAws.Http;

/// <summary>
/// Decides who a request is made as, from the access key it was signed with. This is the only place that
/// decision is made:
/// <list type="bullet">
/// <item>a key the cloud issued (<c>CreateAccessKey</c>, or STS's temporary credentials) is its user or
/// session, which <see cref="InMemoryAwsCloud.IamEnforcement"/> says whether to refuse what its policies do. Its
/// signature must be right, and it must still work;</item>
/// <item>no key at all, one in <see cref="InMemoryAwsCloud.SecretAccessKeys"/> (whose signature is checked), or
/// the account's own id is the root user of the cloud's account, who may do anything;</item>
/// <item>any other key is the root user too, since tests and applications sign with whatever credentials they
/// have (which is recorded), unless enforcement is <see cref="IamEnforcement.Strict"/>, which refuses it (<see cref="Refuses"/>).</item>
/// </list>
/// </summary>
internal static class AwsCallerResolver
{
    /// <summary>
    /// How long STS still names a user or role that was deleted to a session of it. On AWS a deletion takes a
    /// while to reach STS; every other operation refuses such a session at once.
    /// </summary>
    private static readonly TimeSpan DeletionDelay = TimeSpan.FromSeconds(10);

    /// <summary>Who made <paramref name="request"/>; refuses one signed with an issued key that is wrong or no longer works.</summary>
    /// <param name="cloud">The cloud the request is for.</param>
    /// <param name="request">The request.</param>
    /// <param name="namesDeleted">Whether a session of a user or role deleted a moment ago still works, as it does for GetCallerIdentity.</param>
    /// <param name="call">The request as usage tracking records it, which this tells who made it.</param>
    public static AwsCaller Resolve(InMemoryAwsCloud cloud, AwsSignedRequest request, bool namesDeleted = false, ApiCall? call = null)
    {
        var signature = SignatureOf(request);
        if (call is not null)
        {
            call.Principal = signature?.AccessKeyId;
        }

        var caller = Resolve(cloud, request, signature, namesDeleted, call);
        if (call is not null)
        {
            call.Principal = caller.Arn;
        }

        return caller;
    }

    private static AwsCaller Resolve(InMemoryAwsCloud cloud, AwsSignedRequest request, Signature? signature, bool namesDeleted, ApiCall? call)
    {
        var region = request.Region ?? cloud.CurrentRegion;
        if (signature is null || Identify(cloud, signature.AccessKeyId, signature.SecurityToken, region, request.SourceIp, namesDeleted) is not { } known)
        {
            if (signature is not null)
            {
                if (cloud.SecretAccessKeys?.TryGetValue(signature.AccessKeyId, out var secret) == true)
                {
                    Verify(request, signature, secret);
                }
                else if (Refuses(cloud, signature.AccessKeyId, call))
                {
                    throw new AwsCredentialsException(AwsCredentialsFault.UnknownKey);
                }
            }

            return AwsCaller.Root(cloud.CurrentAccountId, request.SourceIp, region);
        }

        Verify(request, signature, known.Secret);
        NoteUse(cloud, known.Caller, signature.AccessKeyId, signature.Service);
        return known.Caller;
    }

    /// <summary>
    /// Whether a request signed with <paramref name="accessKeyId"/>, which the cloud didn't issue, is refused for it.
    /// Asked once of each request, as it may be recorded.
    /// </summary>
    public static bool Refuses(InMemoryAwsCloud cloud, string accessKeyId, ApiCall? call) =>
        cloud.SecretAccessKeys?.ContainsKey(accessKeyId) != true
        && !NamesAccount(cloud, accessKeyId)
        && cloud.Refuses(accessKeyId, null, null, "because the cloud issued no such access key", call);

    /// <summary>
    /// Whether a key is the account's id, alone or with a suffix: a DynamoDB client made without credentials signs
    /// with one of its own (see <c>CreateDynamoDbClient</c>).
    /// </summary>
    private static bool NamesAccount(InMemoryAwsCloud cloud, string accessKeyId) =>
        accessKeyId.StartsWith(cloud.CurrentAccountId, StringComparison.Ordinal)
        && (accessKeyId.Length == cloud.CurrentAccountId.Length || accessKeyId[cloud.CurrentAccountId.Length] == '-');

    /// <summary>
    /// Whose access key <paramref name="accessKeyId"/> is, and the secret a request signed with it must have used;
    /// <see langword="null"/> for a key the cloud didn't issue. Refuses one that no longer works.
    /// </summary>
    public static (AwsCaller Caller, string Secret)? Identify(
        InMemoryAwsCloud cloud, string accessKeyId, string? securityToken, string region, IPAddress sourceIp, bool namesDeleted = false)
    {
        var store = cloud.Iam;
        if (!store.Issued(accessKeyId))
        {
            return null;
        }

        lock (store.Gate)
        {
            if (store.AccessKeys.TryGetValue(accessKeyId, out var key))
            {
                if (!key.IsActive || !store.Exists(key.User))
                {
                    throw new AwsCredentialsException(AwsCredentialsFault.UnknownKey);
                }

                return (AwsCaller.Of(cloud.CurrentAccountId, key.User, sourceIp, region), key.Secret);
            }

            if (!store.Sessions.TryGetValue(accessKeyId, out var session))
            {
                // A deleted key of a user's, or a session that ended long ago.
                throw new AwsCredentialsException(accessKeyId.StartsWith(IamIds.LongTermKeyPrefix, StringComparison.Ordinal)
                    ? AwsCredentialsFault.UnknownKey
                    : AwsCredentialsFault.InvalidToken);
            }

            if (!string.Equals(securityToken, session.Token, StringComparison.Ordinal))
            {
                throw new AwsCredentialsException(AwsCredentialsFault.InvalidToken);
            }

            if (session.Principal is { } principal
                && !store.Exists(principal)
                && !(namesDeleted && principal.Deleted + DeletionDelay > store.Now))
            {
                throw new AwsCredentialsException(AwsCredentialsFault.UnknownKey);
            }

            if (session.Expiration <= store.Now)
            {
                throw new AwsCredentialsException(AwsCredentialsFault.Expired);
            }

            return (AwsCaller.Of(cloud.CurrentAccountId, session, sourceIp, region), session.Secret);
        }
    }

    /// <summary>Records that a key, or a session's role, was used, which IAM reports.</summary>
    public static void NoteUse(InMemoryAwsCloud cloud, AwsCaller caller, string accessKeyId, string service)
    {
        var store = cloud.Iam;
        lock (store.Gate)
        {
            if (store.AccessKeys.TryGetValue(accessKeyId, out var key))
            {
                key.LastUsed = store.Now;
                key.LastUsedRegion = caller.Region;
                key.LastUsedService = service;
            }
            else if (caller.Principal is IamRole role)
            {
                role.LastUsed = store.Now;
                role.LastUsedRegion = caller.Region;
            }
        }
    }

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
            throw new AwsCredentialsException(AwsCredentialsFault.SignatureMismatch);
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
