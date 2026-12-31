using System.Globalization;

namespace InMemoryAws.Http;

/// <summary>
/// An AWS Query request's form parameters, read by the path of the member they carry
/// (<c>Tags.member.1.Key</c>). A member the request doesn't name, or names with text that isn't of its
/// type, is refused or absent as the AWS Query protocol has it.
/// </summary>
internal sealed class QueryParameters
{
    private readonly Dictionary<string, string> _values;

    public QueryParameters(Dictionary<string, string> values) => _values = values;

    /// <summary>The path of the <paramref name="index"/>th entry (from 1) of a list.</summary>
    public static string Member(string prefix, int index) =>
        string.Concat(prefix, ".member.", index.ToString(CultureInfo.InvariantCulture));

    /// <summary>The path of the <paramref name="index"/>th entry (from 1) of a map.</summary>
    public static string Entry(string prefix, int index) =>
        string.Concat(prefix, ".entry.", index.ToString(CultureInfo.InvariantCulture));

    /// <summary>Whether the request names the member at <paramref name="path"/>, or anything inside it.</summary>
    public bool HasAny(string path)
    {
        if (_values.ContainsKey(path))
        {
            return true;
        }

        foreach (var key in _values.Keys)
        {
            if (key.Length > path.Length && key[path.Length] == '.' && key.StartsWith(path, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the request sends the list at <paramref name="path"/> with nothing in it (<c>Tags=</c>).</summary>
    public bool IsEmptyList(string path) => _values.TryGetValue(path, out var value) && value.Length == 0;

    public string? String(string path) => _values.TryGetValue(path, out var value) ? value : null;

    public int? Integer(string path)
    {
        if (String(path) is not { Length: > 0 } text)
        {
            return null;
        }

        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw Malformed(path);
    }

    public bool? Boolean(string path) => String(path) switch
    {
        null or "" => null,
        { } text when text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1" => true,
        { } text when text.Equals("false", StringComparison.OrdinalIgnoreCase) || text == "0" => false,
        _ => throw Malformed(path),
    };

    public DateTime? Timestamp(string path)
    {
        if (String(path) is not { Length: > 0 } text)
        {
            return null;
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value.UtcDateTime
            : throw Malformed(path);
    }

    public byte[]? Blob(string path)
    {
        if (String(path) is not { } text)
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw Malformed(path);
        }
    }

    private static AwsServiceException Malformed(string path) =>
        new($"Unable to parse the value of the parameter {path}.") { ErrorCode = "MalformedInput" };
}
