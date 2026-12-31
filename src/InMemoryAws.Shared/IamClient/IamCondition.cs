using System.Globalization;

namespace InMemoryAws.Iam;

/// <summary>One condition of a statement: an operator, a context key, and the values it is compared with.</summary>
internal sealed class IamCondition
{
    /// <summary>The operators, without their qualifier (<c>ForAllValues:</c>) or <c>IfExists</c>.</summary>
    private static readonly HashSet<string> Operators = new(StringComparer.OrdinalIgnoreCase)
    {
        "StringEquals", "StringNotEquals", "StringEqualsIgnoreCase", "StringNotEqualsIgnoreCase", "StringLike", "StringNotLike",
        "NumericEquals", "NumericNotEquals", "NumericLessThan", "NumericLessThanEquals", "NumericGreaterThan", "NumericGreaterThanEquals",
        "DateEquals", "DateNotEquals", "DateLessThan", "DateLessThanEquals", "DateGreaterThan", "DateGreaterThanEquals",
        "Bool", "BinaryEquals", "IpAddress", "NotIpAddress", "ArnEquals", "ArnNotEquals", "ArnLike", "ArnNotLike", "Null",
    };

    private readonly string _operator;
    private readonly string? _set;
    private readonly bool _ifExists;
    private readonly string _key;
    private readonly List<string> _values;

    public IamCondition(string op, string key, List<string> values)
    {
        (_set, _operator, _ifExists) = Split(op);
        _key = key;
        _values = values;
    }

    /// <summary>Whether IAM has the operator a policy names, qualifier and <c>IfExists</c> included, whatever its case.</summary>
    public static bool IsOperator(string name)
    {
        var (_, op, ifExists) = Split(name);
        return Operators.Contains(op) && !(ifExists && op.Equals("Null", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the condition holds for the request; <see langword="null"/> when it can't be evaluated.</summary>
    public bool? Holds(IamRequestContext request, bool variables)
    {
        var actual = request.Values(_key);
        var op = _operator.ToUpperInvariant();
        if (op == "NULL")
        {
            return _values.Count == 1 && !_ifExists && bool.TryParse(_values[0], out var absent) ? absent == (actual.Count == 0) : null;
        }

        if (Comparison(op) is not { } matches)
        {
            return null;
        }

        var negated = op.Contains("NOT", StringComparison.Ordinal);
        if (actual.Count == 0)
        {
            // An absent key fails a positive operator and satisfies a negated one, but for
            // ForAllValues:, which it always satisfies, and ForAnyValue:, which it never does.
            return _ifExists || _set switch
            {
                "FORALLVALUES" => true,
                "FORANYVALUE" => false,
                _ => negated,
            };
        }

        var expected = new List<PolicyPattern>(_values.Count);
        foreach (var value in _values)
        {
            if (IamPolicyVariables.TryExpand(value, variables, request, out var pattern))
            {
                expected.Add(pattern);
            }
        }

        if (expected.Count == 0 && _values.Count > 0)
        {
            return false;
        }

        return _set switch
        {
            "FORALLVALUES" => actual.All(Satisfies),
            "FORANYVALUE" => actual.Any(Satisfies),
            // Without a set operator a multivalued key never matches, a negated operator included.
            _ => !request.IsMultivalued(_key) && Satisfies(actual[0]),
        };

        bool Satisfies(string value) => expected.Exists(pattern => matches(pattern, value)) != negated;
    }

    private static (string? Set, string Operator, bool IfExists) Split(string name)
    {
        string? set = null;
        foreach (var qualifier in new[] { "ForAllValues:", "ForAnyValue:" })
        {
            if (name.StartsWith(qualifier, StringComparison.OrdinalIgnoreCase))
            {
                set = qualifier.TrimEnd(':').ToUpperInvariant();
                name = name.Substring(qualifier.Length);
                break;
            }
        }

        const string suffix = "IfExists";
        var ifExists = name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        return (set, ifExists ? name.Substring(0, name.Length - suffix.Length) : name, ifExists);
    }

    /// <summary>How the operator compares a policy's value with the request's; its negation is left to the caller.</summary>
    private static Func<PolicyPattern, string, bool>? Comparison(string op) => op switch
    {
        "STRINGEQUALS" or "STRINGNOTEQUALS" => static (e, a) => string.Equals(e.Text, a, StringComparison.Ordinal),
        "STRINGEQUALSIGNORECASE" or "STRINGNOTEQUALSIGNORECASE" => static (e, a) => string.Equals(e.Text, a, StringComparison.OrdinalIgnoreCase),
        "STRINGLIKE" or "STRINGNOTLIKE" => static (e, a) => e.Matches(a),
        "ARNEQUALS" or "ARNLIKE" or "ARNNOTEQUALS" or "ARNNOTLIKE" => static (e, a) => e.MatchesArn(a),
        "BOOL" => static (e, a) => string.Equals(e.Text.Trim(), a, StringComparison.OrdinalIgnoreCase),
        "BINARYEQUALS" => static (e, a) => Bytes(e.Text) is { } stated && Bytes(a) is { } reached && stated.AsSpan().SequenceEqual(reached),
        "IPADDRESS" or "NOTIPADDRESS" => static (e, a) => PolicyPattern.InCidr(e.Text, a) ?? false,
        "NUMERICEQUALS" or "NUMERICNOTEQUALS" => static (e, a) => CompareNumbers(e, a) == 0,
        "NUMERICLESSTHAN" => static (e, a) => CompareNumbers(e, a) < 0,
        "NUMERICLESSTHANEQUALS" => static (e, a) => CompareNumbers(e, a) <= 0,
        "NUMERICGREATERTHAN" => static (e, a) => CompareNumbers(e, a) > 0,
        "NUMERICGREATERTHANEQUALS" => static (e, a) => CompareNumbers(e, a) >= 0,
        "DATEEQUALS" or "DATENOTEQUALS" => static (e, a) => CompareDates(e, a) == 0,
        "DATELESSTHAN" => static (e, a) => CompareDates(e, a) < 0,
        "DATELESSTHANEQUALS" => static (e, a) => CompareDates(e, a) <= 0,
        "DATEGREATERTHAN" => static (e, a) => CompareDates(e, a) > 0,
        "DATEGREATERTHANEQUALS" => static (e, a) => CompareDates(e, a) >= 0,
        _ => null,
    };

    /// <summary>The request's number against the policy's; <see langword="null"/> (which satisfies no comparison) when either isn't one.</summary>
    private static int? CompareNumbers(PolicyPattern stated, string actual) =>
        double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
        && double.TryParse(stated.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var e)
            ? a.CompareTo(e)
            : null;

    private static int? CompareDates(PolicyPattern stated, string actual) =>
        Instant(actual) is { } a && Instant(stated.Text) is { } e ? a.CompareTo(e) : null;

    /// <summary>A date IAM accepts: ISO 8601, or seconds since 1970.</summary>
    private static DateTimeOffset? Instant(string text)
    {
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds)
            && seconds is > -62135596800 and < 253402300800)
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            ? date
            : null;
    }

    private static byte[]? Bytes(string text)
    {
        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
