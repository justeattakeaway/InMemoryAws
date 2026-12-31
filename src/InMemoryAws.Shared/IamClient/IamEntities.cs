using InMemoryAws.Iam.Model;

namespace InMemoryAws.Iam;

/// <summary>A policy document written into a user, group or role.</summary>
internal sealed record IamInlinePolicy(string Name, IamPolicyDocument Document);

/// <summary>What users, groups and roles share: a name in a path, and policies written into them or attached to them.</summary>
internal abstract class IamIdentity
{
    public required string Name { get; set; }

    public required string Path { get; set; }

    public required string Id { get; init; }

    public required string Arn { get; set; }

    public required DateTime CreateDate { get; init; }

    /// <summary>The kind as IAM's messages and ARNs name it: <c>user</c>, <c>group</c> or <c>role</c>.</summary>
    public abstract string Kind { get; }

    /// <summary>The policies written into it, by name (whose case IAM ignores).</summary>
    public SortedDictionary<string, IamInlinePolicy> InlinePolicies { get; } = new(StringComparer.Ordinal);

    /// <summary>The ARNs of the managed policies attached to it, in the order they were attached.</summary>
    public List<string> AttachedPolicies { get; } = [];
}

/// <summary>An identity that signs requests: a user or a role, which can be tagged and bounded.</summary>
internal abstract class IamPrincipal : IamIdentity
{
    /// <summary>When it was deleted, if it was.</summary>
    public DateTime? Deleted { get; set; }

    public List<Tag> Tags { get; set; } = [];

    /// <summary>The managed policy that caps what the principal's own policies can allow.</summary>
    public string? PermissionsBoundary { get; set; }
}

internal sealed class IamUser : IamPrincipal
{
    public override string Kind => "user";

    /// <summary>The names (lower-cased) of the groups it is in.</summary>
    public SortedSet<string> Groups { get; } = new(StringComparer.Ordinal);
}

internal sealed class IamGroup : IamIdentity
{
    public override string Kind => "group";
}

internal sealed class IamRole : IamPrincipal
{
    public override string Kind => "role";

    /// <summary>Who may assume the role (see <see cref="IamPolicyPrincipals"/> for whom it names).</summary>
    public required string TrustPolicy { get; set; }

    public string? Description { get; set; }

    public int MaxSessionDuration { get; set; } = 3600;

    public int MaxSigninSessionDuration { get; set; }

    public DateTime? LastUsed { get; set; }

    public string? LastUsedRegion { get; set; }

    /// <summary>Whether an AWS service owns the role, so that IAM doesn't let it be changed.</summary>
    public bool IsServiceLinked => Path.StartsWith("/aws-service-role/", StringComparison.Ordinal);
}

internal sealed class IamInstanceProfile
{
    public required string Name { get; init; }

    public required string Path { get; init; }

    public required string Id { get; init; }

    public required string Arn { get; init; }

    public required DateTime CreateDate { get; init; }

    public List<Tag> Tags { get; set; } = [];

    /// <summary>The name (lower-cased) of its role, of which it has at most one.</summary>
    public string? Role { get; set; }
}

/// <summary>A managed policy: a customer's own, or one AWS publishes.</summary>
internal sealed class IamManagedPolicy
{
    public required string Name { get; init; }

    public required string Path { get; init; }

    public required string Id { get; init; }

    public required string Arn { get; init; }

    public required DateTime CreateDate { get; init; }

    public DateTime UpdateDate { get; set; }

    public string? Description { get; init; }

    public bool IsAttachable { get; init; } = true;

    public bool IsAwsManaged { get; init; }

    public List<Tag> Tags { get; set; } = [];

    /// <summary>Its versions, oldest first.</summary>
    public List<IamPolicyVersion> Versions { get; } = [];

    public required string DefaultVersionId { get; set; }

    /// <summary>The number the next version takes; numbers are never used again.</summary>
    public int NextVersion { get; set; } = 2;

    /// <summary>
    /// The document in force; <see langword="null"/> for a policy AWS publishes whose document the cloud
    /// doesn't have.
    /// </summary>
    public IamPolicyDocument? Document => Versions.Find(v => v.Id == DefaultVersionId)?.Document;
}

internal sealed record IamPolicyVersion(string Id, IamPolicyDocument? Document, DateTime CreateDate);

/// <summary>A user's access key.</summary>
internal sealed class IamAccessKey
{
    public required string Id { get; init; }

    public required string Secret { get; init; }

    public required IamUser User { get; init; }

    public required DateTime CreateDate { get; init; }

    public bool IsActive { get; set; } = true;

    public DateTime? LastUsed { get; set; }

    public string? LastUsedRegion { get; set; }

    public string? LastUsedService { get; set; }
}
