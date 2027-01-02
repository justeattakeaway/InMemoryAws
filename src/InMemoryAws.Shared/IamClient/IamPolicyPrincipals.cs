using System.Runtime.CompilerServices;
using System.Text.Json;

namespace InMemoryAws.Iam;

/// <summary>
/// The users, roles and sessions that policies on resources (a role's trust policy, a queue's, a bucket's) name.
/// </summary>
/// <remarks>
/// <para>
/// AWS keeps such a principal as the unique id of whoever had the ARN when the policy was put, so a policy never
/// admits a successor of the same name. Reading the policy back shows the ARN, or, while nobody has that ARN, the
/// id. The cloud leaves the document as it was put and keeps the ids beside it.
/// </para>
/// <para>
/// They are kept by the text itself (the string its resource holds, not one equal to it), so that a resource
/// needs no more than its document, and they go when it does.
/// </para>
/// </remarks>
internal sealed class IamPolicyPrincipals(InMemoryAwsCloud cloud, IamStore store)
{
    private readonly ConditionalWeakTable<string, Bound> _policies = new();

    /// <summary>Binds the principals of a policy that has just been put on a resource to those who have their ARNs now.</summary>
    public void Bind(string? document)
    {
        if (string.IsNullOrEmpty(document) || IsUnused)
        {
            return;
        }

        lock (store.Gate)
        {
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (_, _, value) in Named(document!))
            {
                if (IdOf(value) is { } id)
                {
                    ids[value] = id;
                }
            }

            Keep(document!, ids);
        }
    }

    /// <summary>
    /// Has a policy that was edited (a permission added to it, or removed) name whom it did before, whoever has
    /// their ARNs now. What such an edit adds names only accounts, so nothing in it needs binding.
    /// </summary>
    public void Rebind(string? previous, string? edited)
    {
        if (!string.IsNullOrEmpty(previous) && !string.IsNullOrEmpty(edited) && _policies.TryGetValue(previous!, out var bound) && bound.Ids.Count > 0)
        {
            Keep(edited!, bound.Ids);
        }
    }

    private void Keep(string document, Dictionary<string, string> ids)
    {
        _policies.Remove(document);
        _policies.Add(document, new Bound(ids, IamPolicyDocument.Parse(Replace(document, value => ids.TryGetValue(value, out var id) ? id : value))));
    }

    /// <summary>The policy a resource holds, as it is evaluated: naming unique ids.</summary>
    public IamPolicyDocument Evaluated(string document) =>
        _policies.GetValue(document, static text => new Bound([], IamPolicyDocument.Parse(text))).Document;

    /// <summary>The policy a resource holds, as it is read back: naming ARNs, but for those nobody has any more.</summary>
    public string Shown(string document)
    {
        if (!_policies.TryGetValue(document, out var bound) || bound.Ids.Count == 0)
        {
            return document;
        }

        lock (store.Gate)
        {
            return Replace(document, value => bound.Ids.TryGetValue(value, out var id) && IdOf(value) is null ? id : value);
        }
    }

    /// <summary>
    /// Whether a policy put on <paramref name="resource"/> is refused for naming a principal that isn't there, or can't
    /// be a principal at all (a group). One of an account the cloud can't look in is taken as it is.
    /// </summary>
    public bool RefusesMissing(string document, string resource)
    {
        List<string> missing;
        lock (store.Gate)
        {
            missing = [.. Named(document).Select(named => named.Value).Where(value =>
                Arn.TryParse(value, out var arn) && arn.Service == "iam" && arn.Resource != "root" && cloud.FindAccount(arn.Account) is not null && IdOf(value) is null)];
        }

        // Each is asked about, so that an audit has them all.
        var refused = false;
        foreach (var principal in missing)
        {
            refused |= cloud.Refuses(principal, null, resource, "because the resource's policy names it and there is no such user or role");
        }

        return refused;
    }

    private bool IsUnused => cloud.Accounts is null && store.Users.Count == 0 && store.Roles.Count == 0;

    /// <summary>
    /// The unique id behind the ARN of a user, a role or a role's session, of this account or one served beside it;
    /// <see langword="null"/> when nobody has it. Expects <see cref="IamStore.Gate"/> to be held.
    /// </summary>
    public string? IdOf(string principal)
    {
        if (!Arn.TryParse(principal, out var arn) || cloud.FindAccount(arn.Account)?.Iam is not { } account)
        {
            return null;
        }

        var parts = arn.Resource.Split('/');
        if (arn.Service == "sts")
        {
            return parts is ["assumed-role", var role, var session] && account.Roles.TryGetValue(IamStore.Key(role), out var assumed) && assumed.Name == role
                ? $"{assumed.Id}:{session}"
                : null;
        }

        var name = IamStore.Key(parts[parts.Length - 1]);
        return parts[0] switch
        {
            "user" when account.Users.TryGetValue(name, out var user) && user.Arn == principal => user.Id,
            "role" when account.Roles.TryGetValue(name, out var held) && held.Arn == principal => held.Id,
            _ => null,
        };
    }

    private static string Replace(string document, Func<string, string> principal)
    {
        var bytes = Encoding.UTF8.GetBytes(document);
        using var result = new MemoryStream(bytes.Length);
        var copied = 0;
        foreach (var (start, end, value) in Named(document))
        {
            var replacement = principal(value);
            if (replacement != value)
            {
                result.Write(bytes, copied, start - copied);
                var text = Encoding.UTF8.GetBytes($"\"{replacement}\"");
                result.Write(text, 0, text.Length);
                copied = end;
            }
        }

        if (copied == 0)
        {
            return document;
        }

        result.Write(bytes, copied, bytes.Length - copied);
        return Encoding.UTF8.GetString(result.ToArray());
    }

    /// <summary>Each <c>AWS</c> principal of the policy's statements, and where its JSON string is in the document's UTF-8.</summary>
    private static List<(int Start, int End, string Value)> Named(string document)
    {
        var named = new List<(int, int, string)>();
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(document));
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals("Condition"u8))
                {
                    reader.Skip();
                    continue;
                }

                if (!reader.ValueTextEquals("Principal"u8) && !reader.ValueTextEquals("NotPrincipal"u8))
                {
                    continue;
                }

                reader.Read();
                if (reader.TokenType != JsonTokenType.StartObject)
                {
                    continue;
                }

                var isAws = false;
                for (var depth = reader.CurrentDepth; reader.Read() && !(reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == depth);)
                {
                    if (reader.TokenType == JsonTokenType.PropertyName)
                    {
                        isAws = reader.ValueTextEquals("AWS"u8);
                    }
                    else if (isAws && reader.TokenType == JsonTokenType.String)
                    {
                        named.Add(((int)reader.TokenStartIndex, (int)reader.BytesConsumed, reader.GetString()!));
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Not a policy: it names nobody.
            named.Clear();
        }

        return named;
    }

    /// <summary>The unique ids of the principals a policy names by ARN, and the document naming those instead.</summary>
    private sealed record Bound(Dictionary<string, string> Ids, IamPolicyDocument Document);
}
