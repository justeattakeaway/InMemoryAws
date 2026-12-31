using System.Text.Encodings.Web;
using System.Text.Json;

namespace InMemoryAws.Iam;

/// <summary>
/// How IAM rewrites a role's trust policy when it keeps it: without whitespace, its elements in IAM's own
/// order, a list of one string as the string, and an account id as that account's root ARN. (It keeps every
/// other policy exactly as it was put.)
/// </summary>
internal static class IamTrustPolicyText
{
    private static readonly string[] PolicyOrder = ["Version", "Id", "Statement"];

    private static readonly string[] StatementOrder =
        ["Sid", "Effect", "Principal", "NotPrincipal", "Action", "NotAction", "Resource", "NotResource", "Condition"];

    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Normalize(string document) =>
        Write(document, value => AwsAccountId.IsValid(value) ? $"arn:aws:iam::{value}:root" : value);

    /// <summary>The policy with one <c>AWS</c> principal changed to another.</summary>
    public static string ReplacePrincipal(string document, string from, string to) =>
        Write(document, value => value == from ? to : value);

    private static string Write(string document, Func<string, string> principal)
    {
        using var parsed = JsonDocument.Parse(document);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Options))
        {
            writer.WriteStartObject();
            foreach (var element in Ordered(parsed.RootElement, PolicyOrder))
            {
                writer.WritePropertyName(element.Name);
                if (element.Name != "Statement")
                {
                    element.Value.WriteTo(writer);
                }
                else if (element.Value.ValueKind == JsonValueKind.Array)
                {
                    writer.WriteStartArray();
                    foreach (var statement in element.Value.EnumerateArray())
                    {
                        WriteStatement(writer, statement, principal);
                    }

                    writer.WriteEndArray();
                }
                else
                {
                    WriteStatement(writer, element.Value, principal);
                }
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteStatement(Utf8JsonWriter writer, JsonElement statement, Func<string, string> principal)
    {
        if (statement.ValueKind != JsonValueKind.Object)
        {
            statement.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (var element in Ordered(statement, StatementOrder))
        {
            writer.WritePropertyName(element.Name);
            if (element.Name is "Principal" or "NotPrincipal" && element.Value.ValueKind == JsonValueKind.Object)
            {
                writer.WriteStartObject();
                foreach (var kind in element.Value.EnumerateObject())
                {
                    writer.WritePropertyName(kind.Name);
                    WriteValues(writer, kind.Value, kind.Name == "AWS" ? principal : null);
                }

                writer.WriteEndObject();
            }
            else if (element.Name == "Condition" && element.Value.ValueKind == JsonValueKind.Object)
            {
                element.Value.WriteTo(writer);
            }
            else
            {
                WriteValues(writer, element.Value, null);
            }
        }

        writer.WriteEndObject();
    }

    private static void WriteValues(Utf8JsonWriter writer, JsonElement value, Func<string, string>? rewrite)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            writer.WriteStringValue(rewrite is null ? value.GetString() : rewrite(value.GetString()!));
        }
        else if (value.ValueKind != JsonValueKind.Array)
        {
            value.WriteTo(writer);
        }
        else if (value.GetArrayLength() == 1 && value[0].ValueKind == JsonValueKind.String)
        {
            WriteValues(writer, value[0], rewrite);
        }
        else
        {
            writer.WriteStartArray();
            foreach (var entry in value.EnumerateArray())
            {
                WriteValues(writer, entry, rewrite);
            }

            writer.WriteEndArray();
        }
    }

    private static IEnumerable<JsonProperty> Ordered(JsonElement value, string[] order) =>
        value.EnumerateObject().OrderBy(p => Array.IndexOf(order, p.Name) is >= 0 and var index ? index : order.Length);
}
