using System.Text.Json;

namespace InMemoryAws.Iam;

/// <summary>What a policy, or several, says about a request.</summary>
internal enum IamDecision
{
    /// <summary>No statement is about the request, which denies it unless another policy allows it.</summary>
    NotStated,

    /// <summary>An Allow statement covers it and no Deny does.</summary>
    Allowed,

    /// <summary>A Deny statement covers it, which no Allow overrides.</summary>
    Denied,
}

/// <summary>Whom a policy on a resource lets make a request, which decides what else has a say in it.</summary>
internal enum IamGrant
{
    /// <summary>Nobody, or the caller's account, which leaves it to that account's identity policies.</summary>
    None,

    /// <summary>The caller's role: no identity policy is needed, but its boundary and session policies still cap it.</summary>
    Role,

    /// <summary>The caller itself, or everyone: only a Deny can still refuse it.</summary>
    Caller,
}

/// <summary>
/// A policy document, read once into the statements IAM evaluates. The document is one IAM accepted
/// (<see cref="IamPolicyValidation"/>); a statement it nonetheless can't evaluate allows nothing.
/// </summary>
internal sealed class IamPolicyDocument
{
    private const string CurrentVersion = "2012-10-17";

    private readonly List<Statement> _statements = [];

    private IamPolicyDocument(string text) => Text = text;

    /// <summary>The document as it was put.</summary>
    public string Text { get; }

    /// <summary>Reads a document; one that isn't a policy has no statements, so it says nothing.</summary>
    public static IamPolicyDocument Parse(string text)
    {
        var policy = new IamPolicyDocument(text);
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Statement", out var statements))
            {
                return policy;
            }

            // Policy variables came with the 2012 version of the language; before it, ${...} is text.
            var variables = root.TryGetProperty("Version", out var version)
                && version.ValueKind == JsonValueKind.String && version.GetString() == CurrentVersion;
            if (statements.ValueKind == JsonValueKind.Array)
            {
                foreach (var statement in statements.EnumerateArray())
                {
                    policy.Add(statement, variables);
                }
            }
            else
            {
                policy.Add(statements, variables);
            }
        }
        catch (JsonException)
        {
            return new IamPolicyDocument(text);
        }

        return policy;
    }

    /// <summary>What an identity's policy, a permissions boundary or a session policy says about the request.</summary>
    public IamDecision Evaluate(IamRequestContext request)
    {
        var decision = IamDecision.NotStated;
        foreach (var statement in _statements)
        {
            if (statement.Principals is not null || statement.NotPrincipals is not null || !statement.Covers(request, resourceRequired: true))
            {
                continue;
            }

            if (statement.IsDeny)
            {
                return IamDecision.Denied;
            }

            decision = IamDecision.Allowed;
        }

        return decision;
    }

    /// <summary>
    /// What a policy on a resource (a queue's, or a role's trust policy) says about the request.
    /// <paramref name="grant"/> tells whom its Allow names.
    /// </summary>
    public IamDecision EvaluateAsResource(IamRequestContext request, out IamGrant grant)
    {
        grant = IamGrant.None;
        var decision = IamDecision.NotStated;
        foreach (var statement in _statements)
        {
            var match = statement.MatchPrincipal(request);
            if (match == PrincipalMatch.None || !statement.Covers(request, resourceRequired: false))
            {
                continue;
            }

            if (statement.IsDeny)
            {
                grant = IamGrant.None;
                return IamDecision.Denied;
            }

            decision = IamDecision.Allowed;
            var named = match switch
            {
                PrincipalMatch.Caller => IamGrant.Caller,
                PrincipalMatch.Role => IamGrant.Role,
                _ => IamGrant.None,
            };
            grant = named > grant ? named : grant;
        }

        return decision;
    }

    /// <summary>What several policies, taken together, say about the request.</summary>
    public static IamDecision Evaluate(IEnumerable<IamPolicyDocument> policies, IamRequestContext request)
    {
        var decision = IamDecision.NotStated;
        foreach (var policy in policies)
        {
            switch (policy.Evaluate(request))
            {
                case IamDecision.Denied:
                    return IamDecision.Denied;
                case IamDecision.Allowed:
                    decision = IamDecision.Allowed;
                    break;
            }
        }

        return decision;
    }

    private void Add(JsonElement element, bool variables)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("Effect", out var effect) || effect.ValueKind != JsonValueKind.String
            || effect.GetString() is not ("Allow" or "Deny"))
        {
            return;
        }

        _statements.Add(new Statement
        {
            IsDeny = effect.GetString() == "Deny",
            Variables = variables,
            Actions = Strings(element, "Action"),
            NotActions = Strings(element, "NotAction"),
            Resources = Strings(element, "Resource"),
            NotResources = Strings(element, "NotResource"),
            Principals = PrincipalsOf(element, "Principal"),
            NotPrincipals = PrincipalsOf(element, "NotPrincipal"),
            Conditions = ConditionsOf(element),
        });
    }

    private static List<string>? Strings(JsonElement statement, string name) =>
        statement.TryGetProperty(name, out var value) ? Values(value) : null;

    /// <summary>One value, or a list of them, as the strings IAM compares: booleans and numbers as written.</summary>
    private static List<string> Values(JsonElement value)
    {
        var values = new List<string>();
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in value.EnumerateArray())
            {
                values.AddRange(Values(entry));
            }
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            values.Add(value.GetString()!);
        }
        else if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
        {
            values.Add(value.GetRawText());
        }

        return values;
    }

    private static Dictionary<string, List<string>>? PrincipalsOf(JsonElement statement, string name)
    {
        if (!statement.TryGetProperty(name, out var value))
        {
            return null;
        }

        var principals = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var kind in value.EnumerateObject())
            {
                principals[kind.Name] = Values(kind.Value);
            }
        }
        else
        {
            // "Principal": "*" is everyone, services included.
            principals["AWS"] = Values(value);
            principals["Service"] = Values(value);
            principals["Federated"] = Values(value);
        }

        return principals;
    }

    private static List<IamCondition> ConditionsOf(JsonElement statement)
    {
        var conditions = new List<IamCondition>();
        if (!statement.TryGetProperty("Condition", out var operators) || operators.ValueKind != JsonValueKind.Object)
        {
            return conditions;
        }

        foreach (var op in operators.EnumerateObject())
        {
            if (op.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in op.Value.EnumerateObject())
                {
                    conditions.Add(new IamCondition(op.Name, key.Name, Values(key.Value)));
                }
            }
        }

        return conditions;
    }

    private enum PrincipalMatch
    {
        None,

        /// <summary>The statement names the caller's account.</summary>
        Account,

        /// <summary>The statement names the role the caller is a session of.</summary>
        Role,

        /// <summary>The statement names the caller, its service, or everyone.</summary>
        Caller,
    }

    private sealed class Statement
    {
        public required bool IsDeny { get; init; }

        public required bool Variables { get; init; }

        public List<string>? Actions { get; init; }

        public List<string>? NotActions { get; init; }

        public List<string>? Resources { get; init; }

        public List<string>? NotResources { get; init; }

        public Dictionary<string, List<string>>? Principals { get; init; }

        public Dictionary<string, List<string>>? NotPrincipals { get; init; }

        public required List<IamCondition> Conditions { get; init; }

        public bool Covers(IamRequestContext request, bool resourceRequired) =>
            CoversAction(request.Action) && CoversResource(request, resourceRequired) && ConditionsHold(request);

        public PrincipalMatch MatchPrincipal(IamRequestContext request)
        {
            if (Principals is not null)
            {
                return Match(Principals, request);
            }

            return NotPrincipals is not null && !Excepts(NotPrincipals, request) ? PrincipalMatch.Caller : PrincipalMatch.None;
        }

        /// <summary>
        /// Whether <c>NotPrincipal</c> excepts the caller. A Deny excepts one only if every level of it is named: a
        /// session along with its role and (but on S3) its account.
        /// </summary>
        private bool Excepts(Dictionary<string, List<string>> principals, IamRequestContext request)
        {
            if (!IsDeny || request.Service is not null || !principals.TryGetValue("AWS", out var named) || named.Contains("*"))
            {
                return Match(principals, request) != PrincipalMatch.None;
            }

            if (request.CallerNames.Count == 0)
            {
                return false;
            }

            return named.Exists(value => request.CallerNames.Contains(value, StringComparer.Ordinal))
                && (request.RoleNames.Count == 0 || named.Exists(value => request.RoleNames.Contains(value, StringComparer.Ordinal)))
                && (request.ExceptsWithoutAccount || named.Exists(value => NamesAccount(value, request)));
        }

        private static bool NamesAccount(string value, IamRequestContext request) =>
            request.PrincipalAccount is { } account && (value == account || value == $"arn:aws:iam::{account}:root");

        private static PrincipalMatch Match(Dictionary<string, List<string>> principals, IamRequestContext request)
        {
            if (request.Service is { } service)
            {
                return principals.TryGetValue("Service", out var services) && (services.Contains(service) || services.Contains("*"))
                    ? PrincipalMatch.Caller
                    : PrincipalMatch.None;
            }

            if (!principals.TryGetValue("AWS", out var named))
            {
                return PrincipalMatch.None;
            }

            var match = PrincipalMatch.None;
            foreach (var value in named)
            {
                if (value == "*" || request.CallerNames.Contains(value, StringComparer.Ordinal))
                {
                    return PrincipalMatch.Caller;
                }

                if (request.RoleNames.Contains(value, StringComparer.Ordinal))
                {
                    match = PrincipalMatch.Role;
                }
                else if (match == PrincipalMatch.None && NamesAccount(value, request))
                {
                    match = PrincipalMatch.Account;
                }
            }

            return match;
        }

        private bool CoversAction(string action)
        {
            if (Actions is not null)
            {
                return Actions.Exists(value => new PolicyPattern(value).Matches(action, ignoreCase: true));
            }

            return NotActions is not null && !NotActions.Exists(value => new PolicyPattern(value).Matches(action, ignoreCase: true));
        }

        private bool CoversResource(IamRequestContext request, bool required)
        {
            if (Resources is not null)
            {
                return Resources.Exists(value => IamPolicyVariables.TryExpand(value, Variables, request, out var pattern) && pattern.Matches(request.Resource));
            }

            if (NotResources is null)
            {
                return !required;
            }

            foreach (var value in NotResources)
            {
                // A variable the request can't fill in makes the statement match nothing, not everything.
                if (!IamPolicyVariables.TryExpand(value, Variables, request, out var pattern) || pattern.Matches(request.Resource))
                {
                    return false;
                }
            }

            return true;
        }

        private bool ConditionsHold(IamRequestContext request)
        {
            foreach (var condition in Conditions)
            {
                // A condition that can't be evaluated must not open anything, so it holds only a Deny.
                if (!(condition.Holds(request, Variables) ?? IsDeny))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
