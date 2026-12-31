using System.Net;

namespace InMemoryAws.Iam;

/// <summary>
/// Who made a request: the account's root, a user, or a session of temporary credentials. Only
/// <see cref="Http.AwsCallerResolver"/> decides which.
/// </summary>
internal sealed class AwsCaller
{
    private AwsCaller(string accountId, string arn, string userId)
    {
        AccountId = accountId;
        Arn = arn;
        UserId = userId;
    }

    /// <summary>The account the request is made from.</summary>
    public string AccountId { get; }

    /// <summary>The caller's ARN, as <c>GetCallerIdentity</c> and a refusal name it.</summary>
    public string Arn { get; }

    /// <summary>The caller's unique id, as <c>GetCallerIdentity</c> answers it and <c>aws:userid</c> holds it.</summary>
    public string UserId { get; }

    /// <summary>
    /// The user or role whose policies say what the caller may do; <see langword="null"/> for the root user,
    /// who may do anything in its account.
    /// </summary>
    public IamPrincipal? Principal { get; private init; }

    /// <summary>The session the request was signed with, if it used temporary credentials.</summary>
    public IamSession? Session { get; private init; }

    /// <summary>The user the caller is, which an operation that names no user acts on; <see langword="null"/> when it isn't one.</summary>
    public IamUser? User => Session is null or { Kind: IamSessionKind.Session } ? Principal as IamUser : null;

    public IPAddress SourceIp { get; init; } = IPAddress.Loopback;

    /// <summary>The region the request was made in.</summary>
    public required string Region { get; init; }

    public static AwsCaller Root(string accountId, IPAddress sourceIp, string region) =>
        new(accountId, $"arn:aws:iam::{accountId}:root", accountId) { SourceIp = sourceIp, Region = region };

    public static AwsCaller Of(string accountId, IamUser user, IPAddress sourceIp, string region) =>
        new(accountId, user.Arn, user.Id) { Principal = user, SourceIp = sourceIp, Region = region };

    public static AwsCaller Of(string accountId, IamSession session, IPAddress sourceIp, string region) =>
        new(accountId, session.Arn, session.UserId) { Principal = session.Principal, Session = session, SourceIp = sourceIp, Region = region };
}
