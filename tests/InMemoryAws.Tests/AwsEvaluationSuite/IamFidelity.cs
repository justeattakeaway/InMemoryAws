using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the IAM and STS checks share: reading a refusal, teardown that tolerates a resource already
/// gone, and policy documents as Python's <c>json</c> reads and writes them. Import with
/// <c>using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;</c>.
/// </summary>
public static partial class IamFidelity
{
    private static readonly ConcurrentDictionary<int, JsonSerializerOptions> IndentOptions = new();

    /// <summary>
    /// The checks' <c>_error(fn)</c>: the (code, message) of the refusal <paramref name="call"/> raises.
    /// A call that succeeds fails the check with <paramref name="succeeded"/>'s message.
    /// </summary>
    public static async Task<(string Code, string Message)> Error<T>(Func<Task<T>> call, Func<T, string> succeeded)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(succeeded);
        T result;
        try
        {
            result = await call();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail(succeeded(result));
    }

    /// <inheritdoc cref="Error{T}(Func{Task{T}}, Func{T, string})"/>
    public static async Task<(string Code, string Message)> Error(Func<Task> call, string succeeded)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call();
        }
        catch (AmazonServiceException exc)
        {
            return (exc.ErrorCode, exc.Message);
        }

        throw Fail(succeeded);
    }

    /// <summary>The checks' <c>_error_code(fn)</c>: as <see cref="Error{T}(Func{Task{T}}, Func{T, string})"/>, the code alone.</summary>
    public static async Task<string> ErrorCode<T>(Func<Task<T>> call, Func<T, string> succeeded) => (await Error(call, succeeded)).Code;

    /// <inheritdoc cref="ErrorCode{T}(Func{Task{T}}, Func{T, string})"/>
    public static async Task<string> ErrorCode(Func<Task> call, string succeeded) => (await Error(call, succeeded)).Code;

    /// <summary>
    /// The code boto3 has for an error. S3 answers a HEAD request with no body, where boto3 gives the status
    /// (<c>"404"</c>) and the .NET SDK its name (<c>"NotFound"</c>).
    /// </summary>
    public static string BotoCode(AmazonServiceException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is Amazon.S3.AmazonS3Exception && error.ErrorCode == error.StatusCode.ToString()
            ? ((int)error.StatusCode).ToString(CultureInfo.InvariantCulture)
            : error.ErrorCode;
    }

    /// <summary>
    /// The checks' <c>_quiet(fn)</c> (or <c>_safe</c>, <c>_ignore_no_such_entity</c>): runs
    /// <paramref name="call"/>, and swallows a refusal with one of <paramref name="codes"/>.
    /// </summary>
    public static async Task Ignore(Func<Task> call, params string[] codes)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            await call();
        }
        catch (AmazonServiceException exc) when (codes.Contains(exc.ErrorCode))
        {
        }
    }

    /// <summary>The checks' <c>_teardown(undo, *not_found)</c>: <see cref="Ignore"/> as a cleanup to register.</summary>
    public static Func<Task> Teardown(Func<Task> undo, params string[] codes) => () => Ignore(undo, codes);

    /// <summary><c>json.dumps(value)</c>.</summary>
    public static string Dumps(JsonNode? value) => ResourcePolicyChecks.Dumps(value);

    /// <summary><c>json.dumps(value, ensure_ascii=...)</c>: characters past ASCII as they are when it is false.</summary>
    public static string Dumps(JsonNode? value, bool ensureAscii) => ensureAscii
        ? Dumps(value)
        : EscapedCharacter().Replace(Dumps(value), static match =>
        {
            var character = (char)Convert.ToInt32(match.Groups[2].Value, 16);
            return character < 0x80 ? match.Value : match.Groups[1].Value + character;
        });

    /// <summary><c>json.dumps(value, separators=(",", ":"))</c>.</summary>
    public static string DumpsCompact(JsonNode? value) => ResourcePolicyChecks.Dumps(value, compact: true);

    /// <summary><c>json.dumps(value, sort_keys=True)</c>.</summary>
    public static string DumpsSorted(JsonNode? value) => Dumps(Sorted(value));

    /// <summary><c>json.dumps(value, indent=...)</c>.</summary>
    public static string DumpsIndented(JsonNode? value, int indent) => JsonSerializer.Serialize(value, IndentedBy(indent));

    /// <summary>
    /// A policy document IAM answered, as boto3 hands it to a check: parsed. On the wire it is
    /// URL-encoded JSON text, and the .NET SDK leaves it so.
    /// </summary>
    public static JsonNode? Document(string? encoded) => encoded is null ? null : JsonNode.Parse(Uri.UnescapeDataString(encoded));

    /// <summary>A list, set, tuple or dict of plain values as a JSON value; a single value as itself.</summary>
    public static JsonNode? ToJson(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonNode node:
                return node.DeepClone();
            case string text:
                return JsonValue.Create(text);
            case ITuple tuple:
                return JsonList(Enumerable.Range(0, tuple.Length).Select(i => ToJson(tuple[i])));
            case System.Collections.IDictionary dictionary:
                var result = new JsonObject();
                foreach (System.Collections.DictionaryEntry entry in dictionary)
                {
                    result[(string)entry.Key] = ToJson(entry.Value);
                }

                return result;
            case System.Collections.IEnumerable list:
                return JsonList(list.Cast<object?>().Select(ToJson));
            default:
                return JsonSerializer.SerializeToNode(value);
        }
    }

    /// <summary>A JSON array of <paramref name="items"/>.</summary>
    public static JsonArray JsonList(IEnumerable<JsonNode?> items) => new([.. items.Select(x => x?.DeepClone())]);

    /// <summary><c>{**a, **b}</c>.</summary>
    public static JsonObject JsonMerge(params JsonNode?[] parts)
    {
        var result = new JsonObject();
        foreach (var (name, value) in parts.SelectMany(part => part!.AsObject()))
        {
            result[name] = value?.DeepClone();
        }

        return result;
    }

    /// <summary><c>key in value</c>, for a JSON object's member, an array's element or a string's part.</summary>
    public static bool JsonHas(JsonNode? value, string key) => value switch
    {
        JsonObject members => members.ContainsKey(key),
        JsonArray items => items.Any(x => Py.Equal(x, key)),
        JsonValue text => text.GetValue<string>().Contains(key, StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>A JSON value's truth in Python: false when absent, empty, zero or false.</summary>
    public static bool Truthy(JsonNode? value) => value switch
    {
        null => false,
        JsonObject members => members.Count > 0,
        JsonArray items => items.Count > 0,
        _ => value.GetValueKind() switch
        {
            JsonValueKind.False or JsonValueKind.Null => false,
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => value.GetValue<double>() != 0,
            _ => true,
        },
    };

    /// <summary>A time the SDK answered, as the aware <c>datetime</c> boto3 hands a check.</summary>
    public static DateTimeOffset At(DateTime? time) => new(time!.Value.ToUniversalTime());

    /// <summary>
    /// The <c>creds=</c> of a client, from a dict with the members of a <c>Credentials</c> answer: an IAM
    /// user's access key when it has no <c>SessionToken</c>.
    /// </summary>
    public static Amazon.Runtime.AWSCredentials SigningCredentials(JsonNode creds)
    {
        var accessKeyId = creds["AccessKeyId"]!.GetValue<string>();
        var secretAccessKey = creds["SecretAccessKey"]!.GetValue<string>();
        return creds["SessionToken"]?.GetValue<string>() is { } sessionToken
            ? new Amazon.Runtime.SessionAWSCredentials(accessKeyId, secretAccessKey, sessionToken)
            : new Amazon.Runtime.BasicAWSCredentials(accessKeyId, secretAccessKey);
    }

    /// <summary>The same tag dicts handed to STS, which has its own <c>Tag</c> type in the .NET SDK.</summary>
    public static List<Amazon.SecurityToken.Model.Tag> StsTags(IEnumerable<Amazon.IdentityManagement.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.SecurityToken.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary>The same tag dicts handed to IAM, which has its own <c>Tag</c> type in the .NET SDK.</summary>
    public static List<Amazon.IdentityManagement.Model.Tag> IamTags(IEnumerable<Amazon.SecurityToken.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.IdentityManagement.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary>The same tag dicts handed to S3, which has its own <c>Tag</c> type in the .NET SDK.</summary>
    public static List<Amazon.S3.Model.Tag> S3Tags(IEnumerable<Amazon.IdentityManagement.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.S3.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary>The same tag dicts handed to IAM.</summary>
    public static List<Amazon.IdentityManagement.Model.Tag> IamTags(IEnumerable<Amazon.SimpleNotificationService.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.IdentityManagement.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary>The same tag dicts handed to DynamoDB.</summary>
    public static List<Amazon.DynamoDBv2.Model.Tag> DynamoTags(IEnumerable<Amazon.IdentityManagement.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.DynamoDBv2.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary>The same tag dicts handed to EventBridge.</summary>
    public static List<Amazon.EventBridge.Model.Tag> EventsTags(IEnumerable<Amazon.IdentityManagement.Model.Tag> tags) =>
        [.. tags.Select(t => new Amazon.EventBridge.Model.Tag { Key = t.Key, Value = t.Value })];

    /// <summary><c>text * count</c>.</summary>
    public static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static readonly MethodInfo CloneMethod = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>A request built from keyword arguments a helper was handed, with more members set: <c>op(Name=..., **kwargs)</c>. The request handed in keeps its own.</summary>
    public static T With<T>(T request, Action<T> set) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(set);
        var copy = (T)CloneMethod.Invoke(request, null)!;
        set(copy);
        return copy;
    }

    /// <summary>The member called <paramref name="name"/> of an SDK model, for a check that compares two of them member by member.</summary>
    public static object? Member(object model, string name) => model.GetType().GetProperty(name)!.GetValue(model);

    private static JsonNode? Sorted(JsonNode? value) => value switch
    {
        JsonObject members => new JsonObject(members.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => KeyValuePair.Create(x.Key, Sorted(x.Value)))),
        JsonArray items => new JsonArray([.. items.Select(Sorted)]),
        _ => value?.DeepClone(),
    };

    private static JsonSerializerOptions IndentedBy(int indent) =>
        IndentOptions.GetOrAdd(indent, static size => new JsonSerializerOptions { WriteIndented = true, IndentSize = size, NewLine = "\n" });

    /// <summary>The characters of a policy document in compact JSON.</summary>
    public static int CompactLength(JsonNode? doc) => DumpsCompact(doc).Length;

    /// <summary>The characters of a policy document IAM counts against its size limits: whitespace is free.</summary>
    public static int SignificantLength(string text) => text.Count(static ch => !char.IsWhiteSpace(ch));

    /// <summary>
    /// A valid identity policy whose compact JSON is exactly <paramref name="significant"/> characters, none
    /// of them whitespace, grown by appending S3 object ARNs.
    /// </summary>
    public static JsonNode PolicyOfLength(int significant)
    {
        const string padArn = "arn:aws:s3:::sim2real-size-pad/";
        List<string> resources = [padArn + "k"];
        JsonObject Doc() => new()
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = ToJson(resources) }),
        };

        while (significant - CompactLength(Doc()) is > 0 and var gap)
        {
            var room = 200 - (resources[^1].Length - padArn.Length);
            if (room > 0)
            {
                resources[^1] += new string('k', Math.Min(room, gap));
            }
            else if (gap >= 3 + padArn.Length + 1)
            {
                resources.Add(padArn + "k");
            }
            else
            {
                resources[^1] += new string('k', gap);
            }
        }

        var doc = Doc();
        Ensure(CompactLength(doc) == significant, $"construction: built {CompactLength(doc)}, wanted {significant}");
        return doc;
    }

    /// <summary>The document re-serialised with about <paramref name="whitespace"/> characters of insignificant whitespace.</summary>
    public static string WithWhitespace(JsonNode? doc, int whitespace = 4096)
    {
        var text = DumpsIndented(doc, 1);
        var have = text.Length - SignificantLength(text);
        var per = Math.Max(1, (whitespace - have) / text.Count(static c => c == '\n') + 1);
        text = text.Replace("\n", "\n" + new string(' ', per), StringComparison.Ordinal);
        Ensure(text.Length - SignificantLength(text) >= whitespace, "construction: pad too small");
        Ensure(Py.Equal(JsonNode.Parse(text), doc), "construction: padding changed the document");
        return text;
    }

    [GeneratedRegex(@"(?<!\\)((?:\\\\)*)\\u([0-9a-f]{4})", RegexOptions.CultureInvariant)]
    private static partial Regex EscapedCharacter();
}

/// <summary>
/// AWS's own clock, as the <c>Date</c> header of a client's responses tells it (the SDK keeps the
/// header off its response objects).
/// </summary>
internal sealed class ServerClock
{
    public ServerClock(Amazon.Runtime.AmazonServiceClient client) => client.AfterResponseEvent += (_, e) =>
    {
        if (e is Amazon.Runtime.WebServiceResponseEventArgs response)
        {
            Header = response.ResponseHeaders.TryGetValue("Date", out var date) ? date : null;
        }
    };

    /// <summary>The <c>Date</c> header of the latest response.</summary>
    public string? Header { get; private set; }

    /// <summary>The instant <see cref="Header"/> names.</summary>
    public DateTimeOffset Now => DateTimeOffset.Parse(Header!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
