using System.Text.Encodings.Web;
using System.Text.Json;

namespace InMemoryAws.Iam;

/// <summary>
/// The managed policies AWS publishes (<c>arn:aws:iam::aws:policy/...</c>), read once from
/// <c>AwsManagedPolicies.json</c>. It holds the commonly used ones, not all; some without their document.
/// A document is held as JSON, with the indentation AWS lays it out with (two spaces when the entry doesn't
/// say), or as a string when AWS's text is laid out some other way.
/// </summary>
internal static class AwsManagedPolicies
{
    private static readonly Lazy<Dictionary<string, IamManagedPolicy>> Catalog = new(Load);

    /// <summary>The policies, by ARN in <see cref="IamStore.Key"/>'s form.</summary>
    public static IReadOnlyDictionary<string, IamManagedPolicy> All => Catalog.Value;

    private static Dictionary<string, IamManagedPolicy> Load()
    {
        using var stream = typeof(AwsManagedPolicies).Assembly.GetManifestResourceStream("AwsManagedPolicies.json")!;
        using var catalog = JsonDocument.Parse(stream);
        var policies = new Dictionary<string, IamManagedPolicy>(StringComparer.Ordinal);
        foreach (var entry in catalog.RootElement.EnumerateArray())
        {
            var path = entry.GetProperty("path").GetString()!;
            var name = entry.GetProperty("name").GetString()!;
            var version = entry.GetProperty("version").GetString()!;
            var updated = entry.GetProperty("updated").GetDateTime();
            var policy = new IamManagedPolicy
            {
                Name = name,
                Path = path,
                Id = entry.GetProperty("id").GetString()!,
                Arn = $"arn:aws:iam::aws:policy{path}{name}",
                CreateDate = entry.GetProperty("created").GetDateTime(),
                UpdateDate = updated,
                Description = entry.TryGetProperty("description", out var description) ? description.GetString() : null,
                IsAttachable = !entry.TryGetProperty("attachable", out _),
                IsAwsManaged = true,
                DefaultVersionId = version,
            };
            policy.Versions.Add(new IamPolicyVersion(
                version,
                entry.TryGetProperty("document", out var document) ? IamPolicyDocument.Parse(TextOf(document, entry)) : null,
                updated));
            policies[IamStore.Key(policy.Arn)] = policy;
        }

        return policies;
    }

    private static string TextOf(JsonElement document, JsonElement entry)
    {
        if (document.ValueKind == JsonValueKind.String)
        {
            return document.GetString()!;
        }

        const string written = "  ";
        var indent = entry.TryGetProperty("indent", out var stated) ? stated.GetString()! : written;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(
            buffer, new JsonWriterOptions { Indented = indent.Length > 0, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            document.WriteTo(writer);
        }

        var text = Encoding.UTF8.GetString(buffer.ToArray());
        if (indent.Length == 0)
        {
            return text;
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return indent == written ? string.Join("\n", lines) : string.Join("\n", lines.Select(line =>
        {
            var content = line.TrimStart(' ');
            return string.Concat(Enumerable.Repeat(indent, (line.Length - content.Length) / written.Length)) + content;
        }));
    }
}
