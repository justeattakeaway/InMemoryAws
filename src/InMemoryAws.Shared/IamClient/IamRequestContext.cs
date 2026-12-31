namespace InMemoryAws.Iam;

/// <summary>What one request asks, as IAM evaluates it: an action on a resource, by a principal, in a context.</summary>
internal sealed class IamRequestContext
{
    private readonly Dictionary<string, List<string>> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _multivalued = new(StringComparer.OrdinalIgnoreCase);

    public IamRequestContext(string action, string resource)
    {
        Action = action;
        Resource = resource;
    }

    /// <summary>The action, with its service prefix (<c>iam:GetUser</c>).</summary>
    public string Action { get; }

    /// <summary>The ARN of the resource, or <c>*</c> for an action that has none.</summary>
    public string Resource { get; }

    /// <summary>What names exactly the caller in a policy's <c>AWS</c> principal: its ARN and its unique id.</summary>
    public IReadOnlyList<string> CallerNames { get; init; } = [];

    /// <summary>What names the role of a caller that is a session of one, and so every session of it.</summary>
    public IReadOnlyList<string> RoleNames { get; init; } = [];

    /// <summary>
    /// Whether a Deny whose <c>NotPrincipal</c> names the caller (and, for a session, its role) excepts it even
    /// when it doesn't name the caller's account, as S3's policies do. SQS's don't, as IAM documents.
    /// </summary>
    public bool ExceptsWithoutAccount { get; set; }

    /// <summary>The caller's account, which a policy names to admit whatever principals that account lets in.</summary>
    public string? PrincipalAccount { get; init; }

    /// <summary>The service principal making the request (<c>sns.amazonaws.com</c>), if a service makes it.</summary>
    public string? Service { get; init; }

    /// <summary>Gives a condition key one value; <see langword="null"/> leaves it out.</summary>
    public IamRequestContext Set(string key, string? value)
    {
        if (value is not null)
        {
            _keys[key] = [value];
        }

        return this;
    }

    /// <summary>Gives a multivalued condition key its values (none leaves it out).</summary>
    public IamRequestContext Set(string key, IEnumerable<string> values)
    {
        var list = values.ToList();
        if (list.Count > 0)
        {
            _keys[key] = list;
            _multivalued.Add(key);
        }

        return this;
    }

    /// <summary>The condition keys of the tags a request puts on something.</summary>
    public IamRequestContext SetRequestTags(IEnumerable<KeyValuePair<string, string>> tags)
    {
        var keys = new List<string>();
        foreach (var tag in tags)
        {
            Set("aws:RequestTag/" + tag.Key, tag.Value);
            keys.Add(tag.Key);
        }

        return Set("aws:TagKeys", keys);
    }

    /// <summary>The condition keys of the tags on the resource a request acts on.</summary>
    public IamRequestContext SetResourceTags(IEnumerable<KeyValuePair<string, string>> tags)
    {
        foreach (var tag in tags)
        {
            Set("aws:ResourceTag/" + tag.Key, tag.Value);
        }

        return this;
    }

    /// <summary>The key's values, none when the request lacks it.</summary>
    public IReadOnlyList<string> Values(string key) => _keys.TryGetValue(key, out var values) ? values : [];

    /// <summary>Whether the key is multivalued, however many values it has: only the set operators match one.</summary>
    public bool IsMultivalued(string key) => _multivalued.Contains(key);

    /// <summary>Every condition key the request has, with its values.</summary>
    public IEnumerable<KeyValuePair<string, List<string>>> Keys => _keys;
}
