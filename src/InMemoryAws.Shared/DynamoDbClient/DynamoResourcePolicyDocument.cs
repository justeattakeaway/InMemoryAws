using System.Text.Json;
using System.Text.Json.Nodes;

namespace InMemoryAws.DynamoDb;

/// <summary>
/// The checks DynamoDB makes of a resource policy document before it attaches it to a table or a
/// stream, and the text it then stores.
/// </summary>
/// <remarks>
/// Principals are not resolved: DynamoDB doesn't look them up in the cloud's IAM, so a policy naming a user or role that does
/// not exist is attached as AWS would attach it once that identity exists.
/// </remarks>
internal static class DynamoResourcePolicyDocument
{
    /// <summary>The policy language version IAM assumes for a document that names none.</summary>
    private const string DefaultVersion = "2008-10-17";

    /// <summary>The actions a stream's policy may name; anything else of DynamoDB's is an invalid action name there.</summary>
    private static readonly HashSet<string> StreamActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "DescribeStream",
        "GetRecords",
        "GetShardIterator",
        "ListStreams",
        "GetResourcePolicy",
        "PutResourcePolicy",
        "DeleteResourcePolicy",
    };

    /// <summary>
    /// Checks <paramref name="policy"/> as DynamoDB does for a table (or, when <paramref name="stream"/>,
    /// a stream), returning the text to store: the document as sent, except that a statement's only
    /// action is kept as a string rather than a list, and <c>Version</c> <c>2008-10-17</c> is
    /// filled in when it names none.
    /// </summary>
    /// <exception cref="DynamoDbException">
    /// <c>ValidationException</c> for a document that is not JSON, names another service's actions
    /// (or, on a stream, a table action), or grants everyone access with no condition to bound it.
    /// </exception>
    public static string Validate(string policy, bool stream)
    {
        JsonObject document;
        try
        {
            document = JsonNode.Parse(policy) as JsonObject ?? throw InvalidJson();
        }
        catch (JsonException)
        {
            throw InvalidJson();
        }

        var statements = document["Statement"] switch
        {
            JsonArray list => list.OfType<JsonObject>().ToList(),
            JsonObject single => [single],
            _ => [],
        };
        var actions = statements.SelectMany(s => Strings(s["Action"]).Concat(Strings(s["NotAction"]))).ToList();
        if (actions.Any(a => a != "*" && !a.StartsWith("dynamodb:", StringComparison.OrdinalIgnoreCase)))
        {
            throw DynamoDbErrors.InvalidParameter("Invalid policy document: Action field includes AWS services that are inconsistent with specified vendor");
        }

        if (stream)
        {
            var invalid = actions
                .Where(a => a != "*" && a.IndexOfAny(['*', '?']) < 0 && !StreamActions.Contains(a["dynamodb:".Length..]))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (invalid.Count > 0)
            {
                throw DynamoDbErrors.InvalidParameter(
                    "Invalid policy document: The following action names are invalid: " + string.Join(", ", invalid.Select(a => $"\"{a}\"")));
            }
        }

        if (ResourcePolicy.Parse(ResourcePolicyKind.Table, policy) is { } parsed && parsed.IsPublic())
        {
            throw DynamoDbErrors.Validation(
                "Resource-based policy grants unbounded access in one or more elements. Please revise the policy to ensure least-privilege form of access");
        }

        var rewritten = false;
        foreach (var statement in statements)
        {
            if (statement["Action"] is JsonArray { Count: 1 } action && AsString(action[0]) is { } only)
            {
                statement["Action"] = only;
                rewritten = true;
            }
        }

        if (document.ContainsKey("Version"))
        {
            return rewritten ? document.ToJsonString() : policy;
        }

        var versioned = new JsonObject { ["Version"] = DefaultVersion };
        foreach (var (name, value) in document.ToList())
        {
            document.Remove(name);
            versioned[name] = value;
        }

        return versioned.ToJsonString();
    }

    private static DynamoDbException InvalidJson() =>
        DynamoDbErrors.InvalidParameter("Invalid policy document: This policy contains invalid Json");

    /// <summary>The strings of a value that is one string or a list of them.</summary>
    private static IEnumerable<string> Strings(JsonNode? node) => node switch
    {
        JsonArray list => list.Select(AsString).OfType<string>(),
        _ => AsString(node) is { } single ? [single] : [],
    };

    private static string? AsString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
