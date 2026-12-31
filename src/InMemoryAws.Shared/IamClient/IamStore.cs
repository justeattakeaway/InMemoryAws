namespace InMemoryAws.Iam;

/// <summary>
/// The IAM entities of the cloud's account and the credentials issued for them. IAM is global, so the cloud
/// has one store for every region, behind one lock (<see cref="Gate"/>).
/// </summary>
internal sealed class IamStore
{
    private readonly InMemoryAwsCloud _cloud;

    /// <summary>
    /// The access keys the cloud issued that no longer work: deleted, or of a session that ended. A request
    /// signed with one is refused; it must never pass for a key the cloud knows nothing about.
    /// </summary>
    private readonly HashSet<string> _retiredKeys = new(StringComparer.Ordinal);

    /// <summary>The unique ids of deleted users and roles, by the ARN they had.</summary>
    private readonly Dictionary<string, string> _deletedPrincipals = new(StringComparer.Ordinal);

    private DateTime _nextSweep;

    public IamStore(InMemoryAwsCloud cloud) => _cloud = cloud;

    /// <summary>Guards everything in the store.</summary>
    public object Gate { get; } = new();

    public SortedDictionary<string, IamUser> Users { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, IamGroup> Groups { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, IamRole> Roles { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, IamInstanceProfile> InstanceProfiles { get; } = new(StringComparer.Ordinal);

    /// <summary>The account's own managed policies, by name.</summary>
    public SortedDictionary<string, IamManagedPolicy> Policies { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, IamAccessKey> AccessKeys { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, IamSession> Sessions { get; } = new(StringComparer.Ordinal);

    /// <summary>The time on the cloud's clock, in the whole seconds IAM and STS keep.</summary>
    public DateTime Now
    {
        get
        {
            var now = _cloud.TimeProvider.GetUtcNow().UtcDateTime;
            return new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        }
    }

    /// <summary>How a name is looked up: IAM keeps the case of a name but ignores it.</summary>
#pragma warning disable CA1308 // The order of the keys is the order IAM lists them in.
    public static string Key(string name) => name.ToLowerInvariant();
#pragma warning restore CA1308

    /// <summary>Whether the cloud issued <paramref name="accessKeyId"/>, whether or not it still works.</summary>
    public bool Issued(string accessKeyId)
    {
        lock (Gate)
        {
            return AccessKeys.ContainsKey(accessKeyId) || Sessions.ContainsKey(accessKeyId) || _retiredKeys.Contains(accessKeyId);
        }
    }

    /// <summary>The managed policy an ARN names, the account's own or one of AWS's.</summary>
    public IamManagedPolicy? FindPolicy(string arn)
    {
        if (AwsManagedPolicies.All.TryGetValue(Key(arn), out var published))
        {
            return published;
        }

        return arn.Contains(":policy/", StringComparison.Ordinal)
            && Policies.TryGetValue(Key(arn.Substring(arn.LastIndexOf('/') + 1)), out var policy)
            && string.Equals(policy.Arn, arn, StringComparison.OrdinalIgnoreCase)
                ? policy
                : null;
    }

    /// <summary>Every user, group and role.</summary>
    public IEnumerable<IamIdentity> Identities => Users.Values.Concat<IamIdentity>(Groups.Values).Concat(Roles.Values);

    /// <summary>Deletes an access key, and remembers that it was one.</summary>
    public void Retire(IamAccessKey key)
    {
        AccessKeys.Remove(key.Id);
        _retiredKeys.Add(key.Id);
    }

    /// <summary>Whether the user or role is still the one the credentials were issued for, not a successor of the same name.</summary>
    public bool Exists(IamPrincipal principal) => principal switch
    {
        IamUser user => Users.TryGetValue(Key(user.Name), out var held) && ReferenceEquals(held, user),
        IamRole role => Roles.TryGetValue(Key(role.Name), out var held) && ReferenceEquals(held, role),
        _ => false,
    };

    /// <summary>Keeps a new session, and lets go of those that ended an hour or more ago.</summary>
    public void Add(IamSession session)
    {
        var now = Now;
        if (now >= _nextSweep)
        {
            foreach (var ended in Sessions.Values.Where(s => s.Expiration.AddHours(1) <= now).ToList())
            {
                Sessions.Remove(ended.AccessKeyId);
                _retiredKeys.Add(ended.AccessKeyId);
            }

            _nextSweep = now.AddMinutes(10);
        }

        Sessions[session.AccessKeyId] = session;
    }

    /// <summary>
    /// Rewrites the trust policies that name a user or role being deleted to name its unique id instead, as
    /// IAM does.
    /// </summary>
    public void Forget(IamPrincipal principal)
    {
        _deletedPrincipals[principal.Arn] = principal.Id;
        RenamePrincipal(principal.Arn, principal.Id);
    }

    /// <summary>Has the trust policies that named a deleted user or role name the new one that has its ARN.</summary>
    public void Recall(IamPrincipal principal)
    {
        if (_deletedPrincipals.TryGetValue(principal.Arn, out var id))
        {
            _deletedPrincipals.Remove(principal.Arn);
            RenamePrincipal(id, principal.Arn);
        }
    }

    private void RenamePrincipal(string from, string to)
    {
        foreach (var role in Roles.Values)
        {
            if (role.TrustPolicy.Text.Contains(from, StringComparison.Ordinal))
            {
                role.TrustPolicy = IamPolicyDocument.Parse(IamTrustPolicyText.ReplacePrincipal(role.TrustPolicy.Text, from, to));
            }
        }
    }
}
