namespace InMemoryAws.Http;

/// <summary>
/// How IAM words a request that breaks its model's constraints (<c>ValidationError</c>). It doesn't quote
/// the value, and answers a broken pattern outside a list with a sentence of its own.
/// </summary>
internal static class IamValidation
{
    private const string PatternClause = "Member must satisfy regular expression pattern: ";

    /// <summary>Marks a clause that is a whole message by itself rather than one of several.</summary>
    private const char Sentence = '\u0001';

    public static string Missing(string path) =>
        path is "tags" or "tagKeys" or "policyInputList" or "actionNames"
            ? $"Value null at '{path}' failed to satisfy constraint: Member must not be null"
            : $"Value at '{path}' failed to satisfy constraint: Member must not be null";

    public static string Clause(string value, string path, string requirement)
    {
        var inList = path.Contains('.', StringComparison.Ordinal);
        if (path == "marker")
        {
            return Sentence + "Invalid Marker.";
        }

        if (!inList && path != "instanceProfileName" && requirement.StartsWith(PatternClause, StringComparison.Ordinal))
        {
            var form = requirement.Substring(PatternClause.Length) switch
            {
                @"[\w+=,.@-]+" => "It must contain only alphanumeric characters and/or the following: +=,.@_-",
                @"[\w]+" => "It must contain only alphanumeric characters.",
                @"(\u002F)|(\u002F[\u0021-\u007E]+\u002F)" or @"((/[A-Za-z0-9\.,\+@=_-]+)*)/" =>
                    path == "pathPrefix"
                        ? "It must begin with the / character and contain only alphanumeric characters and/or / characters."
                        : "It must begin and end with / and contain only alphanumeric characters and/or / characters.",
                @"\u002F[\u0021-\u007F]*" => "It must begin with the / character and contain only alphanumeric characters and/or / characters.",
                @"[\u0009\u000A\u000D\u0020-\u00FF]+" or @"[\u0020-\u00FF]+" or @"[\u0009\u000A\u000D\u0020-\u007E\u00A1-\u00FF]*" =>
                    "It must contain only printable ASCII characters.",
                _ => null,
            };
            if (form is not null)
            {
                return Sentence + $"The specified value for {path} is invalid. {form}";
            }
        }

        const string set = "Member must satisfy constraint: [";
        if (requirement.StartsWith(set, StringComparison.Ordinal) && !requirement.Contains("Member must not be null", StringComparison.Ordinal))
        {
            requirement = $"{requirement.TrimEnd(']')}, Member must not be null]";
        }

        return $"Value at '{path}' failed to satisfy constraint: {requirement}";
    }

    public static void ThrowIfAny(List<string> violations)
    {
        if (violations.Count == 0)
        {
            return;
        }

        // A value of the wrong form is reported for that alone, even one that is also empty or too long.
        if (violations.Find(v => v[0] == Sentence) is { } sentence
            && violations.TrueForAll(v => v[0] == Sentence || v.Contains("must have length", StringComparison.Ordinal)))
        {
            throw new AwsServiceException(sentence.Substring(1)) { ErrorCode = "ValidationError" };
        }

        var clauses = new List<string>();
        var bounded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var violation in violations)
        {
            // An empty value is reported for that alone, not for its pattern too.
            var path = violation[0] == Sentence ? null : violation.Substring(0, violation.IndexOf("' failed", StringComparison.Ordinal));
            if (path is null || (bounded.Contains(path) && violation.Contains(PatternClause, StringComparison.Ordinal)))
            {
                continue;
            }

            bounded.Add(path);
            clauses.Add(violation);
        }

        throw new AwsServiceException(clauses.Count > 0 ? AwsValidation.Envelope(clauses) : violations[0].Substring(1))
        {
            ErrorCode = "ValidationError",
        };
    }
}
