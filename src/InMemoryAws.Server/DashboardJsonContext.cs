using System.Text.Json.Serialization;
using static InMemoryAws.Server.DashboardApi;

namespace InMemoryAws.Server;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = false)]
[JsonSerializable(typeof(CloudState))]
[JsonSerializable(typeof(QueueMessages))]
[JsonSerializable(typeof(IReadOnlyList<IamAuditEntry>))]
[JsonSerializable(typeof(PublishTopicRequest))]
[JsonSerializable(typeof(PublishTopicResponse))]
[JsonSerializable(typeof(RedriveResponse))]
internal sealed partial class DashboardJsonContext : JsonSerializerContext;
