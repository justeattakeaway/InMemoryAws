using System.Text.Json;
using System.Text.Json.Nodes;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>
/// Validation and evaluation of SNS subscription filter policies.
/// See https://docs.aws.amazon.com/sns/latest/dg/sns-subscription-filter-policies.html
/// </summary>
internal static partial class SnsFilterPolicy
{
    public const string MessageAttributesScope = "MessageAttributes";
    public const string MessageBodyScope = "MessageBody";

    /// <summary>The largest a filter policy may be, in bytes of UTF-8.</summary>
    private const int MaxBytes = 256 * 1024;

    /// <summary>The most leaf keys one rule of a filter policy may have.</summary>
    private const int MaxKeys = 5;

    /// <summary>The most value combinations a filter policy may have.</summary>
    private const int MaxCombinations = 150;

    /// <summary>The deepest a <see cref="MessageBodyScope"/> filter policy may nest.</summary>
    private const int MaxNestingDepth = 5;

    /// <summary>
    /// Parses a filter policy string. Returns <see langword="null"/> for an empty policy (no
    /// filtering). Assumes the policy has already passed <see cref="Validate"/>; malformed JSON
    /// is treated as "no filter" rather than throwing, since it can only get here via a bug.
    /// </summary>
    public static JsonObject? Parse(string? policy)
    {
        if (string.IsNullOrWhiteSpace(policy))
        {
            return null;
        }

        try
        {
            return EventRulerJsonReader.Read(policy!, quoteSource: false) as JsonObject;
        }
        catch (EventRulerPatternException)
        {
            return null;
        }
    }

    /// <summary>Validates that <paramref name="scope"/> is a supported FilterPolicyScope value.</summary>
    public static bool IsValidScope(string? scope) =>
        string.Equals(scope, MessageAttributesScope, StringComparison.Ordinal) ||
        string.Equals(scope, MessageBodyScope, StringComparison.Ordinal);

    /// <summary>
    /// Validates a filter policy for the given scope, throwing <see cref="InternalInvalidParameterException"/>
    /// with SNS's message when it is malformed. An empty policy, or <c>{}</c>, is valid and means "no filter".
    /// </summary>
    /// <remarks>
    /// SNS checks a policy in stages, and so does this: the text may take up to <see cref="MaxBytes"/>
    /// bytes and must be JSON; its compact form must
    /// follow the filter grammar (operators and their operands, reported with the position reached);
    /// a <see cref="MessageAttributesScope"/> policy must be flat; and once <c>$or</c> branches are
    /// expanded, no rule may have more than <see cref="MaxKeys"/> leaf keys or the policy more than
    /// <see cref="MaxCombinations"/> value combinations.
    /// </remarks>
    public static void Validate(string? policy, string scope)
    {
        if (string.IsNullOrWhiteSpace(policy))
        {
            return;
        }

        if (Encoding.UTF8.GetByteCount(policy!) > MaxBytes)
        {
            throw Invalid($"must be at most {MaxBytes} bytes long in UTF-8 encoding");
        }

        JsonNode? document;
        try
        {
            document = EventRulerJsonReader.Read(policy!, quoteSource: false);
        }
        catch (EventRulerPatternException ex)
        {
            throw Invalid($"failed to parse JSON. {ex.Message}");
        }

        if (document is JsonObject { Count: 0 })
        {
            return;
        }

        EventRulerRules compiled;
        try
        {
            compiled = EventRulerGrammar.Compile(WriteCompact(document));
        }
        catch (EventRulerPatternException ex)
        {
            throw Invalid(ex.Message);
        }

        if (compiled.IsNested && !string.Equals(scope, MessageBodyScope, StringComparison.Ordinal))
        {
            throw new InternalInvalidParameterException(
                $"Invalid parameter: Filter policy scope {MessageAttributesScope} does not support nested filter policy");
        }

        if (compiled.Rules.Any(rule => rule.Count > MaxKeys))
        {
            throw Invalid($"Filter policy can not have more than {MaxKeys} keys");
        }

        // Each rule contributes the product, over its leaf keys, of the key's value count times its
        // nesting depth; $or branches are separate rules, so their contributions add up.
        long combinations = 0;
        foreach (var rule in compiled.Rules)
        {
            long product = 1;
            foreach (var (values, depth) in rule.Values)
            {
                product = Math.Min(product * values * depth, MaxCombinations + 1);
            }
            combinations += product;
        }

        if (combinations > MaxCombinations)
        {
            throw Invalid("Filter policy is too complex");
        }

        if (compiled.Rules.Any(rule => rule.Values.Any(leaf => leaf.Depth > MaxNestingDepth)))
        {
            throw Invalid($"Filter policy can only have up to {MaxNestingDepth} levels of nesting");
        }

        ValidateWildcardComplexity(document);
    }

    /// <summary>The most wildcards one <c>wildcard</c> pattern may hold.</summary>
    private const int MaxWildcardsPerPattern = 3;

    /// <summary>The most wildcard complexity points a filter policy may score.</summary>
    private const int MaxWildcardComplexity = 100;

    /// <summary>
    /// SNS caps wildcard patterns: each holds at most <see cref="MaxWildcardsPerPattern"/> wildcards,
    /// and the policy scores at most <see cref="MaxWildcardComplexity"/> points, where a pattern with
    /// one wildcard is 1 point and one with more is 3 points a wildcard, and each field scores the sum
    /// of its patterns' points times the number of its patterns, summed over the policy's fields.
    /// </summary>
    private static void ValidateWildcardComplexity(JsonNode? document)
    {
        long total = 0;
        Walk(document);
        if (total > MaxWildcardComplexity)
        {
            throw new InternalInvalidParameterException("Invalid parameter: Wildcard complexity too high");
        }

        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (_, value) in obj)
                    {
                        Walk(value);
                    }

                    break;
                case JsonArray array when array.Any(v => v is JsonObject):
                    var patterns = new List<string>();
                    foreach (var value in array)
                    {
                        if (value is JsonObject matcher)
                        {
                            CollectWildcards(matcher, patterns);
                            if (!matcher.ContainsKey("wildcard") && !matcher.ContainsKey("anything-but"))
                            {
                                Walk(matcher);
                            }
                        }
                    }

                    long points = 0;
                    foreach (var pattern in patterns)
                    {
                        var wildcards = CountWildcards(pattern);
                        if (wildcards > MaxWildcardsPerPattern)
                        {
                            throw new InternalInvalidParameterException(
                                "Invalid parameter: Wildcard complexity too high: pattern exceeds maximum allowed wildcards");
                        }

                        points += wildcards <= 1 ? wildcards : 3 * wildcards;
                    }

                    total += points * patterns.Count;
                    break;
            }
        }
    }

    private static void CollectWildcards(JsonObject matcher, List<string> patterns)
    {
        if (matcher["wildcard"] is JsonValue wildcard && wildcard.TryGetValue<string>(out var pattern))
        {
            patterns.Add(pattern);
        }

        if (matcher["anything-but"] is JsonObject anythingBut)
        {
            switch (anythingBut["wildcard"])
            {
                case JsonValue value when value.TryGetValue<string>(out var single):
                    patterns.Add(single);
                    break;
                case JsonArray list:
                    patterns.AddRange(list.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>());
                    break;
            }
        }
    }

    /// <summary>The unescaped <c>*</c> characters of a wildcard pattern.</summary>
    private static int CountWildcards(string pattern)
    {
        var count = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\\')
            {
                i++;
            }
            else if (pattern[i] == '*')
            {
                count++;
            }
        }

        return count;
    }

    private static InternalInvalidParameterException Invalid(string message) =>
        new($"Invalid parameter: FilterPolicy: {message}");

    /// <summary>
    /// Returns true when the subscription should receive a message with the given body and attributes.
    /// A subscription without a filter policy always matches; one with a non-empty attribute-scoped
    /// policy never matches a message that carries no attributes.
    /// </summary>
    public static bool Matches(SnsSubscription subscription, string message, Dictionary<string, MessageAttributeValue>? attributes)
    {
        JsonPatternMatcher.FlattenedDocument? cachedAttributes = null;
        return Matches(subscription, message, attributes, ref cachedAttributes);
    }

    public static bool Matches(
        SnsSubscription subscription,
        string message,
        Dictionary<string, MessageAttributeValue>? attributes,
        ref JsonPatternMatcher.FlattenedDocument? cachedAttributes)
    {
        var compiled = subscription.CompiledFilterPolicy;
        if (compiled is null)
        {
            return true;
        }

        if (string.Equals(subscription.FilterPolicyScope, MessageBodyScope, StringComparison.Ordinal))
        {
            // Body-scoped policies require the message to be a JSON object; anything else is dropped.
            var body = EventRulerDocument.ParseObject(message);
            return body is not null && JsonPatternMatcher.Matches(compiled, body);
        }

        // An attribute-scoped policy with any condition never matches a message published without
        // any attributes, not even one that only asks for an attribute to be absent.
        if (!compiled.IsEmpty && attributes is not { Count: > 0 })
        {
            return false;
        }

        cachedAttributes ??= JsonPatternMatcher.FlattenDocument(AttributesToJson(attributes));
        return JsonPatternMatcher.Matches(compiled, cachedAttributes);
    }

    /// <summary>
    /// Projects SNS message attributes onto a JSON object so the shared matcher can evaluate them.
    /// <c>String</c> becomes a JSON string, <c>Number</c> a JSON number, <c>String.Array</c> is read as
    /// JSON, and <c>Binary</c> attributes are ignored (they can't be filtered on).
    /// </summary>
    /// <remarks>
    /// SNS reads attribute values as JSON text: a <c>String.Array</c> as it stands, a <c>String</c>
    /// between quotes. A <c>String</c> holding a double quote therefore matches only when the publisher
    /// escaped it with a backslash. An attribute whose text isn't JSON when read so is left out, and
    /// matches no condition on its value.
    /// </remarks>
    private static JsonObject AttributesToJson(Dictionary<string, MessageAttributeValue>? attributes)
    {
        var result = new JsonObject();
        if (attributes is null)
        {
            return result;
        }

        foreach (var (name, attribute) in attributes)
        {
            var dataType = attribute.DataType ?? "String";
            var value = attribute.StringValue;
            if (value is null)
            {
                continue;
            }

            if (string.Equals(dataType, "String.Array", StringComparison.Ordinal))
            {
                // An array of scalars, or one string; anything else can't match any candidate.
                if (TryReadJson(value, out var node)
                    && (node is JsonArray array
                        ? array.All(element => element is null or JsonValue)
                        : node is JsonValue scalar && scalar.GetValueKind() == JsonValueKind.String))
                {
                    result[name] = node;
                }
            }
            else if (dataType.StartsWith("Number", StringComparison.Ordinal))
            {
                result[name] = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    ? JsonValue.Create(number)
                    : JsonValue.Create(value);
            }
            else if (dataType.StartsWith("String", StringComparison.Ordinal))
            {
                // Only a quote or a backslash makes the text read as anything but itself.
                if (value.IndexOfAny(JsonStringSyntax) < 0)
                {
                    result[name] = JsonValue.Create(value);
                }
                else if (TryReadJson($"\"{value}\"", out var text))
                {
                    result[name] = text;
                }
            }
        }

        return result;
    }

    private static readonly char[] JsonStringSyntax = ['"', '\\'];

    private static bool TryReadJson(string text, out JsonNode? node)
    {
        try
        {
            node = EventRulerJsonReader.Read(text, quoteSource: false);
            return true;
        }
        catch (EventRulerPatternException)
        {
            node = null;
            return false;
        }
    }
}
