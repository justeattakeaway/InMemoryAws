using System.Net;

namespace InMemoryAws.Iam;

/// <summary>
/// A role an AWS service acts with on the account's behalf (a replication role, an event rule's). Unless the cloud
/// enforces IAM (<see cref="InMemoryAwsCloud.IamEnforcement"/>), a service may use any role it is told of.
/// </summary>
internal static class ServiceRole
{
    /// <summary>
    /// Whether <paramref name="service"/> (<c>events.amazonaws.com</c>) may assume the role called <paramref name="arn"/>
    /// for the resource <paramref name="source"/> (a rule), which its trust policy can ask for as <c>aws:SourceArn</c>.
    /// </summary>
    public static bool IsAssumable(InMemoryAwsCloud cloud, string arn, string service, string source)
    {
        if (cloud.IamEnforcement == IamEnforcement.Off)
        {
            return true;
        }

        lock (cloud.Iam.Gate)
        {
            return IsAssumable(cloud, Find(cloud.Iam, arn), arn, service, source);
        }
    }

    /// <summary>
    /// What <paramref name="service"/> may do with the role called <paramref name="arn"/> for the resource
    /// <paramref name="source"/>; <see langword="null"/> for anything.
    /// </summary>
    public static CallerAccess? Assume(InMemoryAwsCloud cloud, string arn, string service, string source, string region)
    {
        if (cloud.IamEnforcement == IamEnforcement.Off)
        {
            return null;
        }

        lock (cloud.Iam.Gate)
        {
            var role = Find(cloud.Iam, arn);
            var assumable = IsAssumable(cloud, role, arn, service, source);
            if (assumable && (role is null || !Trusts(cloud, role, service, source)))
            {
                // Let through, so there is nothing to hold the service to.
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
                    Arn = $"arn:aws:sts::{cloud.CurrentAccountId}:assumed-role/{role?.Name ?? arn.Substring(arn.LastIndexOf('/') + 1)}/{session}",
                    UserId = $"{role?.Id}:{session}",
                    Principal = role,
                    // A service that can't assume the role can do nothing with it.
                    Policies = assumable ? null : [],
                },
                IPAddress.Loopback,
                region));
        }
    }

    private static bool IsAssumable(InMemoryAwsCloud cloud, IamRole? role, string arn, string service, string source) =>
        (role is not null && Trusts(cloud, role, service, source))
        || !cloud.Refuses(service, "sts:AssumeRole", arn, role is null ? "because there is no such role" : "because the role's trust policy doesn't allow it");

    private static IamRole? Find(IamStore store, string arn) =>
        store.Roles.TryGetValue(IamStore.Key(arn.Substring(arn.LastIndexOf('/') + 1)), out var role) && role.Arn == arn ? role : null;

    private static bool Trusts(InMemoryAwsCloud cloud, IamRole role, string service, string source) =>
        cloud.Iam.Principals.Evaluated(role.TrustPolicy).EvaluateAsResource(
            new IamRequestContext("sts:AssumeRole", role.Arn) { Service = service }
                .Set("aws:SourceAccount", cloud.CurrentAccountId)
                .Set("aws:SourceArn", source),
            out _) == IamDecision.Allowed;
}
