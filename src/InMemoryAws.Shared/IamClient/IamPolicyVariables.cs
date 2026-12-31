namespace InMemoryAws.Iam;

/// <summary>Policy variables: <c>${aws:username}</c> in a resource or a condition value stands for the request's own value.</summary>
internal static class IamPolicyVariables
{
    /// <summary>
    /// Replaces the variables in <paramref name="value"/>. False when the request has no single value for
    /// one of them (and it states no default, <c>${key, 'default'}</c>): such a value matches nothing.
    /// </summary>
    public static bool TryExpand(string value, bool enabled, IamRequestContext request, out PolicyPattern pattern)
    {
        var next = enabled ? value.IndexOf("${", StringComparison.Ordinal) : -1;
        if (next < 0)
        {
            pattern = new PolicyPattern(value);
            return true;
        }

        var text = new StringBuilder(value.Length);
        var literal = new List<bool>(value.Length);
        var position = 0;
        while (next >= 0)
        {
            var end = value.IndexOf('}', next);
            if (end < 0)
            {
                break;
            }

            Append(value.Substring(position, next - position), isLiteral: false);
            var name = value.Substring(next + 2, end - next - 2);
            if (name is "*" or "?" or "$")
            {
                Append(name, isLiteral: true);
            }
            else if (Resolve(name, request) is { } resolved)
            {
                Append(resolved, isLiteral: true);
            }
            else
            {
                pattern = default;
                return false;
            }

            position = end + 1;
            next = value.IndexOf("${", position, StringComparison.Ordinal);
        }

        Append(value.Substring(position), isLiteral: false);
        pattern = new PolicyPattern(text.ToString(), [.. literal]);
        return true;

        void Append(string part, bool isLiteral)
        {
            text.Append(part);
            for (var i = 0; i < part.Length; i++)
            {
                literal.Add(isLiteral);
            }
        }
    }

    private static string? Resolve(string name, IamRequestContext request)
    {
        string? fallback = null;
        var comma = name.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0)
        {
            fallback = name.Substring(comma + 1).Trim();
            fallback = fallback.Length >= 2 && fallback[0] == '\'' && fallback[fallback.Length - 1] == '\''
                ? fallback.Substring(1, fallback.Length - 2)
                : null;
            name = name.Substring(0, comma);
        }

        var values = request.Values(name.Trim());
        return values.Count switch
        {
            0 => fallback,
            1 => values[0],
            _ => null,
        };
    }
}
