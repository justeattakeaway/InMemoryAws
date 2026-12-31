using System.Net;

namespace InMemoryAws.Iam;

/// <summary>
/// A role an AWS service acts with on the account's behalf (a replication role, an event rule's). A cloud that
/// was given no user or role doesn't know what roles there are, so it lets a service use any role it is told of.
/// </summary>
internal static class ServiceRole
{
    /// <summary>Whether <paramref name="service"/> (<c>events.amazonaws.com</c>) may assume the role called <paramref name="arn"/>.</summary>
    public static bool IsAssumable(InMemoryAwsCloud cloud, string arn, string service)
    {
        lock (cloud.Iam.Gate)
        {
            return Find(cloud.Iam, arn) is { } role ? Trusts(cloud, role, service) : cloud.Iam.Principals.IsUnused;
        }
    }

    /// <summary>
    /// What <paramref name="service"/> may do with the role called <paramref name="arn"/>; <see langword="null"/>
    /// when the cloud has no such role to say.
    /// </summary>
    public static CallerAccess? Assume(InMemoryAwsCloud cloud, string arn, string service, string region)
    {
        lock (cloud.Iam.Gate)
        {
            if (Find(cloud.Iam, arn) is not { } role)
            {
                return null;
            }

            var session = service.Substring(0, service.IndexOf('.', StringComparison.Ordinal));
            var now = cloud.Iam.Now;
            return new CallerAccess(cloud, AwsCaller.Of(
                cloud.CurrentAccountId,
                new IamSession
                {
                    Kind = IamSessionKind.AssumedRole,
                    AccessKeyId = string.Empty,
                    Secret = string.Empty,
                    Token = string.Empty,
                    Issued = now,
                    Expiration = now.AddHours(1),
                    Arn = $"arn:aws:sts::{cloud.CurrentAccountId}:assumed-role/{role.Name}/{session}",
                    UserId = $"{role.Id}:{session}",
                    Principal = role,
                    // A service the role doesn't trust can do nothing with it.
                    Policies = Trusts(cloud, role, service) ? null : [],
                },
                IPAddress.Loopback,
                region));
        }
    }

    private static IamRole? Find(IamStore store, string arn) =>
        store.Roles.TryGetValue(IamStore.Key(arn.Substring(arn.LastIndexOf('/') + 1)), out var role) && role.Arn == arn ? role : null;

    private static bool Trusts(InMemoryAwsCloud cloud, IamRole role, string service) =>
        cloud.Iam.Principals.Evaluated(role.TrustPolicy).EvaluateAsResource(
            new IamRequestContext("sts:AssumeRole", role.Arn) { Service = service }.Set("aws:SourceAccount", cloud.CurrentAccountId),
            out _) == IamDecision.Allowed;
}
