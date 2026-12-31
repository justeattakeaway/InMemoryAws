using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The pieces of Python's <c>str</c> and <c>re</c> the IAM and STS checks use, and how
/// <see cref="Repr"/> and <see cref="Equal"/> read those services' SDK models: as the dicts boto3 answers.
/// </summary>
public static partial class Py
{
    /// <summary><c>str(value)</c>: text as it is, anything else as <c>repr</c> writes it.</summary>
    public static string Str(object? value) => value switch
    {
        string text => text,
        JsonValue json when json.TryGetValue<string>(out var text) => text,
        _ => Repr(value),
    };

    /// <summary><c>re.fullmatch(pattern, text)</c>; a failed match has <see cref="Group.Success"/> false.</summary>
    public static Match FullMatch(string pattern, string? text) => Regex.Match(text ?? "", $@"\A(?:{pattern})\z", RegexOptions.CultureInvariant);

    /// <inheritdoc cref="FullMatch(string, string?)"/>
    public static Match FullMatch(Regex pattern, string? text)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return Regex.Match(text ?? "", $@"\A(?:{pattern})\z", pattern.Options);
    }

    /// <summary><c>re.match(pattern, text)</c>: at the start of the text.</summary>
    public static Match MatchStart(string pattern, string? text) => Regex.Match(text ?? "", $@"\A(?:{pattern})", RegexOptions.CultureInvariant);

    /// <inheritdoc cref="MatchStart(string, string?)"/>
    public static Match MatchStart(Regex pattern, string? text)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return Regex.Match(text ?? "", $@"\A(?:{pattern})", pattern.Options);
    }

    /// <summary><c>re.search(pattern, text)</c>.</summary>
    public static Match Search(string pattern, string? text) => Regex.Match(text ?? "", pattern, RegexOptions.CultureInvariant);

    /// <inheritdoc cref="Search(string, string?)"/>
    public static Match Search(Regex pattern, string? text)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return pattern.Match(text ?? "");
    }

    /// <summary><c>text[:count]</c>, which is the whole text when it is shorter.</summary>
    public static string Head(string text, int count)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= count ? text : text[..count];
    }

    /// <summary><c>text.partition(separator)</c>.</summary>
    public static (string Before, string Separator, string After) Partition(string text, string separator)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(separator);
        var at = text.IndexOf(separator, StringComparison.Ordinal);
        return at < 0 ? (text, "", "") : (text[..at], separator, text[(at + separator.Length)..]);
    }

    /// <summary><c>text.rpartition(separator)</c>.</summary>
    public static (string Before, string Separator, string After) RPartition(string text, string separator)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(separator);
        var at = text.LastIndexOf(separator, StringComparison.Ordinal);
        return at < 0 ? ("", "", text) : (text[..at], separator, text[(at + separator.Length)..]);
    }

    /// <summary><c>text.rsplit(separator, count)</c>: at most <paramref name="count"/> splits, from the end.</summary>
    public static List<string> RSplit(string text, string separator, int count)
    {
        var parts = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var (before, found, after) = RPartition(text, separator);
            if (found.Length == 0)
            {
                break;
            }

            parts.Insert(0, after);
            text = before;
        }

        parts.Insert(0, text);
        return parts;
    }

    /// <summary><c>isinstance(value, str)</c> of a parsed JSON value.</summary>
    public static bool IsString(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.String;

    private static bool IsSdkModel(object value) =>
        value.GetType().Namespace is "Amazon.IdentityManagement.Model" or "Amazon.SecurityToken.Model" && value is not Exception;

    /// <summary>The members the service answered, as boto3's dict has them.</summary>
    private static void WriteModel(StringBuilder builder, object value, bool sortKeys)
    {
        var members = value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.Name is not ("ResponseMetadata" or "ContentLength" or "HttpStatusCode"))
            .Select(p => (p.Name, Value: p.GetValue(value)))
            .Where(p => p.Value is not null)
            .OrderBy(p => p.Name, StringComparer.Ordinal);
        builder.Append('{');
        var first = true;
        foreach (var (name, member) in members)
        {
            builder.Append(first ? "" : ", ");
            first = false;
            WriteString(builder, name);
            builder.Append(": ");
            Write(builder, member, sortKeys);
        }

        builder.Append('}');
    }

    private static void WriteTime(StringBuilder builder, object value)
    {
        var time = value is DateTime local ? new DateTimeOffset(local.ToUniversalTime()) : ((DateTimeOffset)value).ToUniversalTime();
        builder.Append("datetime(").Append(time.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture)).Append(')');
    }
}
