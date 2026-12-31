using System.Text.Json;
using System.Text.RegularExpressions;

namespace InMemoryAws.Iam;

/// <summary>What IAM refuses about a policy document when it is put, in the order IAM looks.</summary>
internal static class IamPolicyValidation
{
    public const string SyntaxErrors = "Syntax errors in policy.";

    private const string NoStatements = "Policy has no statements";
    private const string StatesPrincipal = "Policy document should not specify a principal.";
    private const string MissingVendor = "Actions/Conditions must be prefaced by a vendor, e.g., iam, sdb, ec2, etc.";

    private static readonly string[] PolicyElements = ["Version", "Id", "Statement"];

    private static readonly string[] StatementElements =
        ["Sid", "Effect", "Principal", "NotPrincipal", "Action", "NotAction", "Resource", "NotResource", "Condition"];

    private static readonly string[] TrustActions =
    [
        "sts:AssumeRole", "sts:AssumeRoleWithSAML", "sts:AssumeRoleWithWebIdentity",
        "sts:TagSession", "sts:SetSourceIdentity", "sts:SetContext",
    ];

    /// <summary>The kinds of principal a trust policy names, in the order IAM checks them.</summary>
    private static readonly string[] PrincipalKinds = ["AWS", "Service", "Federated", "CanonicalUser"];

    /// <summary>A managed policy, checked in full.</summary>
    public static void CheckManaged(string document)
    {
        using var parsed = ParseObject(document, SyntaxErrors);
        var root = parsed.RootElement;
        var statements = Statements(root, SyntaxErrors);
        Require(statements.Count > 0, SyntaxErrors);

        foreach (var statement in statements)
        {
            Require(statement.ValueKind == JsonValueKind.Object, SyntaxErrors);
            Require(!NamesAny(statement, "Principal", "NotPrincipal"), StatesPrincipal);
            Require(NamesAny(statement, "Action", "NotAction"), "Policy statement must contain actions.");
            Require(NamesAny(statement, "Resource", "NotResource"), "Policy statement must contain resources.");
        }

        CheckGrammar(root, statements);
        Require(Version(root) != "2008-10-17", "Policy document must be version 2012-10-17 or greater.");
        CheckValues(root, statements, SyntaxErrors);
    }

    /// <summary>An inline policy, whose elements IAM checks less closely than a managed policy's.</summary>
    public static void CheckInline(string document)
    {
        using var parsed = ParseObject(document, SyntaxErrors);
        var root = parsed.RootElement;
        var statements = Statements(root, NoStatements);
        foreach (var statement in statements)
        {
            Require(statement.ValueKind == JsonValueKind.Object, SyntaxErrors);
            Require(!NamesAny(statement, "Principal", "NotPrincipal"), StatesPrincipal);
        }

        CheckValues(root, statements, "The policy failed legacy parsing");
    }

    /// <summary>A session policy, as STS refuses one: it repeats its JSON parser's own words, and names what it can't use.</summary>
    public static void CheckSession(string document, bool explainsEnd = true)
    {
        try
        {
            EventRulerJsonReader.Read(document, quoteSource: false);
        }
        catch (EventRulerPatternException unreadable)
        {
            throw IamErrors.MalformedPolicy(
                explainsEnd || !unreadable.Message.StartsWith("Unexpected end-of-input", StringComparison.Ordinal)
                    ? "Unexpected IOException: " + unreadable.Message
                    : SyntaxErrors);
        }

        using var parsed = ParseObject(document, SyntaxErrors);
        var statements = Statements(parsed.RootElement, NoStatements);
        Require(statements.Count > 0, NoStatements);
        foreach (var statement in statements)
        {
            Require(statement.ValueKind == JsonValueKind.Object, SyntaxErrors);
            foreach (var element in new[] { "Principal", "NotPrincipal" })
            {
                Require(!statement.TryGetProperty(element, out _), $"Has prohibited field {element}");
            }

            if (statement.TryGetProperty("Effect", out var effect) && effect.ValueKind == JsonValueKind.String && effect.GetString() is not ("Allow" or "Deny"))
            {
                throw IamErrors.MalformedPolicy($"Invalid effect: {effect.GetString()}");
            }

            foreach (var resource in StringsOf(statement, "Resource").Concat(StringsOf(statement, "NotResource")))
            {
                Require(resource == "*" || resource.Split(':').Length >= 6, $"The following resources are invalid : {resource}");
            }
        }

        CheckGrammar(parsed.RootElement, statements);
        CheckValues(parsed.RootElement, statements, SyntaxErrors);
    }

    /// <summary>
    /// A role's trust policy. <paramref name="principalExists"/> says whether a user or role ARN it names
    /// is there, as far as the cloud can tell.
    /// </summary>
    public static void CheckTrust(string document, Func<string, bool> principalExists)
    {
        CheckTrustForm(document);
        using var parsed = JsonDocument.Parse(document);
        foreach (var statement in Statements(parsed.RootElement, NoStatements))
        {
            if (Principals(statement, "AWS").FirstOrDefault(p => !principalExists(p)) is { } missing)
            {
                throw InvalidPrincipal("AWS", missing);
            }
        }
    }

    /// <summary>Everything about a trust policy but whether the principals it names exist.</summary>
    public static void CheckTrustForm(string document)
    {
        using var parsed = ParseObject(document, "This policy contains invalid Json");
        var statements = Statements(parsed.RootElement, NoStatements);
        foreach (var statement in statements)
        {
            Require(
                statement.ValueKind != JsonValueKind.Object || NamesAny(statement, "Principal", "NotPrincipal"),
                "Missing required field Principal");
        }

        if (UnreadablePrincipal(document) is { } position)
        {
            throw IamErrors.MalformedPolicy($"Syntax error at position ({position.Line},{position.Column})");
        }

        var objects = statements.Where(s => s.ValueKind == JsonValueKind.Object).ToList();
        foreach (var statement in objects)
        {
            if (statement.TryGetProperty("NotPrincipal", out _))
            {
                throw IamErrors.MalformedPolicy(
                    statement.TryGetProperty("Effect", out var effect) && effect.ValueKind == JsonValueKind.String && effect.GetString() == "Allow"
                        ? "Allow with NotPrincipal is not allowed."
                        : "AssumeRole policy must not contain NotPrincipal field.");
            }
        }

        foreach (var statement in objects)
        {
            foreach (var element in new[] { "Resource", "NotResource" })
            {
                Require(!statement.TryGetProperty(element, out _), $"Has prohibited field {element}");
            }
        }

        Require(!objects.Exists(LacksVendor), MissingVendor);
        Require(
            objects.SelectMany(ActionsOf).All(action => TrustActions.Any(known => new PolicyPattern(action).Matches(known, ignoreCase: true))),
            "AssumeRole policy may only specify STS AssumeRole actions.");
        foreach (var kind in PrincipalKinds)
        {
            if (objects.SelectMany(s => Principals(s, kind)).FirstOrDefault(value => !NamesPrincipal(kind, value)) is { } unreadable)
            {
                throw InvalidPrincipal(kind, unreadable);
            }
        }

        CheckGrammar(parsed.RootElement, statements);
        CheckValues(parsed.RootElement, statements, SyntaxErrors);
    }

    private static AwsServiceException InvalidPrincipal(string kind, string value) =>
        IamErrors.MalformedPolicy($"Invalid principal in policy: \"{kind.ToUpperInvariant()}\":\"{value}\"");

    private static JsonDocument ParseObject(string document, string refusal)
    {
        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(document);
        }
        catch (JsonException)
        {
            throw IamErrors.MalformedPolicy(refusal);
        }

        if (parsed.RootElement.ValueKind == JsonValueKind.Object)
        {
            return parsed;
        }

        parsed.Dispose();
        throw IamErrors.MalformedPolicy(refusal);
    }

    private static List<JsonElement> Statements(JsonElement policy, string refusal)
    {
        if (!policy.TryGetProperty("Statement", out var statement))
        {
            throw IamErrors.MalformedPolicy(refusal);
        }

        return statement.ValueKind == JsonValueKind.Array ? [.. statement.EnumerateArray()] : [statement];
    }

    private static string? Version(JsonElement policy) =>
        policy.TryGetProperty("Version", out var version) && version.ValueKind == JsonValueKind.String ? version.GetString() : null;

    /// <summary>The shape of the policy language: known elements, one spelling of each, readable and unique ids, real conditions.</summary>
    private static void CheckGrammar(JsonElement policy, List<JsonElement> statements)
    {
        Require(policy.EnumerateObject().All(e => PolicyElements.Contains(e.Name, StringComparer.Ordinal)), SyntaxErrors);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in statements.Where(s => s.ValueKind == JsonValueKind.Object))
        {
            Require(statement.EnumerateObject().All(e => StatementElements.Contains(e.Name, StringComparer.Ordinal)), SyntaxErrors);
            foreach (var element in new[] { "Action", "Resource", "Principal" })
            {
                Require(!statement.TryGetProperty(element, out _) || !statement.TryGetProperty("Not" + element, out _), SyntaxErrors);
            }

            if (statement.TryGetProperty("Sid", out var sid))
            {
                Require(sid.ValueKind == JsonValueKind.String, SyntaxErrors);
                var id = sid.GetString()!;
                Require(
                    id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9')),
                    "Statement IDs (SID) must be alpha-numeric. Check that your input satisfies the regular expression [0-9A-Za-z]*");
                Require(ids.Add(id), "Statement IDs (SID) in a single policy must be unique.");
            }

            Require(!statement.TryGetProperty("Condition", out var condition) || IsCondition(condition), SyntaxErrors);
        }
    }

    private static bool IsCondition(JsonElement condition) =>
        condition.ValueKind == JsonValueKind.Object
        && condition.EnumerateObject().All(op =>
            IamCondition.IsOperator(op.Name)
            && op.Value.ValueKind == JsonValueKind.Object
            && op.Value.EnumerateObject().All(key => key.Value.ValueKind == JsonValueKind.Array
                ? key.Value.GetArrayLength() > 0 && key.Value.EnumerateArray().All(IsScalar)
                : IsScalar(key.Value)));

    private static bool IsScalar(JsonElement value) =>
        value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;

    /// <summary>The values IAM reads: the version, each effect, action and resource.</summary>
    private static void CheckValues(JsonElement policy, List<JsonElement> statements, string miscasedEffect)
    {
        Require(!policy.TryGetProperty("Version", out _) || Version(policy) is "2012-10-17" or "2008-10-17", SyntaxErrors);
        foreach (var statement in statements.Where(s => s.ValueKind == JsonValueKind.Object))
        {
            if (statement.TryGetProperty("Effect", out var effect))
            {
                var stated = effect.ValueKind == JsonValueKind.String ? effect.GetString() : null;
                if (stated is not ("Allow" or "Deny"))
                {
                    throw IamErrors.MalformedPolicy(
                        string.Equals(stated, "Allow", StringComparison.OrdinalIgnoreCase) || string.Equals(stated, "Deny", StringComparison.OrdinalIgnoreCase)
                            ? miscasedEffect
                            : SyntaxErrors);
                }
            }

            Require(!LacksVendor(statement), MissingVendor);
            foreach (var resource in StringsOf(statement, "Resource").Concat(StringsOf(statement, "NotResource")))
            {
                Require(
                    resource == "*" || resource.StartsWith("arn:", StringComparison.Ordinal) || resource.Split(':').Length >= 6,
                    $"Resource {resource} must be in ARN format or \"*\".");
            }
        }
    }

    /// <summary>Whether an action or a condition key names no service: IAM wants <c>iam:GetUser</c>, not <c>GetUser</c>.</summary>
    private static bool LacksVendor(JsonElement statement)
    {
        if (ActionsOf(statement).Any(action => action != "*" && action.IndexOf(':', StringComparison.Ordinal) <= 0))
        {
            return true;
        }

        return statement.TryGetProperty("Condition", out var condition) && condition.ValueKind == JsonValueKind.Object
            && condition.EnumerateObject().Any(op => op.Value.ValueKind == JsonValueKind.Object
                && op.Value.EnumerateObject().Any(key => key.Name.IndexOf(':', StringComparison.Ordinal) <= 0));
    }

    private static IEnumerable<string> ActionsOf(JsonElement statement) =>
        StringsOf(statement, "Action").Concat(StringsOf(statement, "NotAction"));

    private static IEnumerable<string> StringsOf(JsonElement statement, string element) =>
        statement.TryGetProperty(element, out var value) ? StringsOf(value) : [];

    private static IEnumerable<string> StringsOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(StringsOf),
        _ => [],
    };

    /// <summary>The principals of one kind a statement names.</summary>
    private static IEnumerable<string> Principals(JsonElement statement, string kind) =>
        statement.ValueKind == JsonValueKind.Object
        && statement.TryGetProperty("Principal", out var principal)
        && principal.ValueKind == JsonValueKind.Object
        && principal.TryGetProperty(kind, out var named)
            ? StringsOf(named)
            : [];

    /// <summary>Whether a statement states one of two elements with something in it.</summary>
    private static bool NamesAny(JsonElement statement, string element, string complement) =>
        (statement.TryGetProperty(element, out var value) && NamesSomething(value))
        || (statement.TryGetProperty(complement, out value) && NamesSomething(value));

    private static bool NamesSomething(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Length > 0,
        JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.Object => value.EnumerateObject().Any(),
        JsonValueKind.Null => false,
        _ => true,
    };

    private static bool NamesPrincipal(string kind, string value) => kind switch
    {
        "AWS" => value == "*" || AwsAccountId.IsValid(value) || IsPrincipalArn(value) || IamIds.IsPrincipalId(value),
        "Service" => IsHost(value),
        "Federated" => value.StartsWith("arn:", StringComparison.Ordinal)
            ? Arn.TryParse(value, out var arn) && arn is { Service: "iam", Region: "" } && AwsAccountId.IsValid(arn.Account)
                && Regex.IsMatch(arn.Resource, "^(saml|oidc)-provider/.+", RegexOptions.CultureInvariant)
            : IsHost(value.Split('/')[0]) && !value.Any(char.IsWhiteSpace),
        _ => value.Length == 64 && value.All(char.IsLetterOrDigit),
    };

    private static bool IsHost(string value) =>
        value.Split('.') is { Length: >= 2 } labels
        && labels.All(label => label.Length > 0 && label.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-'));

    /// <summary>Whether an ARN is one a trust policy can name: an account's root, a user, a role, or a session of either.</summary>
    private static bool IsPrincipalArn(string value) =>
        Arn.TryParse(value, out var arn) && arn.Region.Length == 0 && AwsAccountId.IsValid(arn.Account)
        && (arn.Service switch
        {
            "iam" => arn.Resource == "root" || HasName(arn.Resource, "user/") || HasName(arn.Resource, "role/"),
            "sts" => HasName(arn.Resource, "assumed-role/") || HasName(arn.Resource, "federated-user/"),
            _ => false,
        })
        && value.IndexOf('*', StringComparison.Ordinal) < 0;

    private static bool HasName(string resource, string kind) =>
        resource.StartsWith(kind, StringComparison.Ordinal) && resource.Length > kind.Length && resource[resource.Length - 1] != '/';

    /// <summary>
    /// Where a trust policy states a principal IAM can't read, as the line and column IAM names: text other
    /// than <c>*</c>, a kind of principal it doesn't know, or a value that isn't text.
    /// </summary>
    private static (int Line, int Column)? UnreadablePrincipal(string document)
    {
        var bytes = Encoding.UTF8.GetBytes(document);
        var reader = new Utf8JsonReader(bytes);
        string? statementElement = null;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName)
            {
                statementElement = reader.GetString();
                continue;
            }

            if (statementElement is not ("Principal" or "NotPrincipal"))
            {
                statementElement = null;
                continue;
            }

            statementElement = null;
            if (reader.TokenType == JsonTokenType.String)
            {
                if (reader.GetString() != "*")
                {
                    return Position(bytes, (int)reader.TokenStartIndex + 1);
                }

                continue;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return Position(bytes, (int)reader.TokenStartIndex);
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var known = PrincipalKinds.Contains(reader.GetString()!, StringComparer.Ordinal);
                reader.Read();
                var start = (int)reader.TokenStartIndex + (reader.TokenType == JsonTokenType.String ? 1 : 0);
                if (!known || reader.TokenType is not (JsonTokenType.String or JsonTokenType.StartArray))
                {
                    return Position(bytes, start);
                }

                if (reader.TokenType == JsonTokenType.StartArray)
                {
                    while (reader.Read() && reader.TokenType == JsonTokenType.String)
                    {
                    }

                    if (reader.TokenType != JsonTokenType.EndArray)
                    {
                        return Position(bytes, start);
                    }
                }
            }
        }

        return null;
    }

    private static (int Line, int Column) Position(byte[] document, int offset)
    {
        var before = Encoding.UTF8.GetString(document, 0, offset);
        var newline = before.LastIndexOf('\n');
        return (before.Count(c => c == '\n') + 1, before.Length - newline);
    }

    private static void Require(bool holds, string refusal)
    {
        if (!holds)
        {
            throw IamErrors.MalformedPolicy(refusal);
        }
    }
}
