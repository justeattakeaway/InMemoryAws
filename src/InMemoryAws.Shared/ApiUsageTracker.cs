using System.Text.Json;

namespace InMemoryAws;

/// <summary>
/// Tracks API operations executed against the in-memory AWS cloud, whichever service and caller they are for.
/// Provides methods to query usage and generate IAM policy documents.
/// </summary>
public sealed class ApiUsageTracker
{
    private readonly object _gate = new();
    private readonly Queue<ApiOperation> _operations = new();
    private int? _maxOperations;

    /// <summary>
    /// Gets all recorded operations, in the order they ended.
    /// </summary>
    public IReadOnlyList<ApiOperation> Operations
    {
        get
        {
            lock (_gate)
            {
                return _operations.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets or sets how many operations are kept: once there are more, the oldest are forgotten, and nothing
    /// here counts them. <see langword="null"/>, the default, keeps them all, so set it on a cloud that runs for long.
    /// </summary>
    public int? MaxOperations
    {
        get => _maxOperations;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            lock (_gate)
            {
                _maxOperations = value;
                Trim();
            }
        }
    }

    /// <summary>
    /// Records an API operation.
    /// </summary>
    internal void RecordOperation(ApiOperation operation)
    {
        lock (_gate)
        {
            _operations.Enqueue(operation);
            Trim();
        }
    }

    private void Trim()
    {
        while (_operations.Count > _maxOperations)
        {
            _operations.Dequeue();
        }
    }

    /// <summary>
    /// Gets all unique IAM actions that were used (e.g., "sqs:SendMessage", for SendMessageBatch too).
    /// </summary>
    /// <returns>A collection of unique action strings.</returns>
    public IEnumerable<string> GetUsedActions() =>
        Permissions().Select(permission => permission.Action).Distinct().OrderBy(action => action, StringComparer.Ordinal);

    /// <summary>
    /// Gets all unique resource ARNs that were accessed.
    /// </summary>
    /// <returns>A collection of unique resource ARN strings.</returns>
    public IEnumerable<string> GetAccessedResources() => Resources(Permissions());

    /// <summary>
    /// Gets all unique IAM actions of a specific service (e.g., "sqs" or "sns").
    /// </summary>
    /// <param name="service">The service name to filter by.</param>
    /// <returns>A collection of unique action strings for the specified service.</returns>
    public IEnumerable<string> GetUsedActionsForService(string service) =>
        GetUsedActions().Where(action => IsOf(service, action));

    /// <summary>
    /// Gets all unique resource ARNs for a specific service (e.g., "sqs" or "sns").
    /// </summary>
    /// <param name="service">The service name to filter by.</param>
    /// <returns>A collection of unique resource ARN strings for the specified service.</returns>
    public IEnumerable<string> GetAccessedResourcesForService(string service) =>
        Resources(Permissions().Where(permission => IsOf(service, permission.Action)));

    private IEnumerable<ApiPermission> Permissions() => Operations.SelectMany(operation => operation.Permissions);

    private static IOrderedEnumerable<string> Resources(IEnumerable<ApiPermission> permissions) =>
        permissions.Select(permission => permission.Resource).Where(ApiPermission.IsOneResource).Distinct().OrderBy(arn => arn, StringComparer.Ordinal);

    private static bool IsOf(string service, string action) => string.Equals(ServiceOf(action), service, StringComparison.OrdinalIgnoreCase);

    /// <summary>The service prefix of an action: <c>sqs</c> of <c>sqs:SendMessage</c>.</summary>
    private static string ServiceOf(string action) => action.Substring(0, action.IndexOf(':', StringComparison.Ordinal));

    /// <summary>
    /// Generates a minimal IAM policy JSON document covering all observed API usage, whoever made it: attached to a
    /// user or role, it lets them do the same (see <see cref="GenerateIamStatements"/>).
    /// </summary>
    /// <returns>A JSON string representing an IAM policy document.</returns>
    public string GenerateIamPolicyJson()
    {
        var statements = GenerateIamStatements();

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("Version", "2012-10-17");
            writer.WriteStartArray("Statement");

            foreach (var statement in statements)
            {
                writer.WriteStartObject();
                writer.WriteString("Effect", statement.Effect);

                writer.WriteStartArray("Action");
                foreach (var action in statement.Actions)
                {
                    writer.WriteStringValue(action);
                }
                writer.WriteEndArray();

                writer.WriteStartArray("Resource");
                foreach (var resource in statement.Resources)
                {
                    writer.WriteStringValue(resource);
                }
                writer.WriteEndArray();

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Generates IAM policy statements as structured objects.
    /// Useful for programmatic manipulation of the policy.
    /// </summary>
    /// <returns>A list of IAM statement objects.</returns>
    /// <remarks>
    /// A statement holds actions of one service that were used on the same resources, so no action is allowed on a
    /// resource it wasn't used on, except that an S3 object stands for every object of its bucket.
    /// </remarks>
    public IReadOnlyList<IamStatement> GenerateIamStatements()
    {
        var resourcesOf = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var permission in Permissions())
        {
            if (!resourcesOf.TryGetValue(permission.Action, out var resources))
            {
                resourcesOf.Add(permission.Action, resources = new SortedSet<string>(StringComparer.Ordinal));
            }

            resources.Add(InPolicy(permission.Resource));
        }

        return
        [
            .. resourcesOf
                .GroupBy(used => (ServiceOf(used.Key), string.Join("\n", used.Value)), used => used)
                .OrderBy(statement => statement.Key.Item1, StringComparer.Ordinal)
                .Select(statement => new IamStatement
                {
                    Effect = "Allow",
                    Actions = [.. statement.Select(used => used.Key)],
                    Resources = [.. statement.First().Value],
                }),
        ];
    }

    /// <summary>The resource a policy names to allow an action on <paramref name="resource"/>.</summary>
    private static string InPolicy(string resource)
    {
        const string bucketPrefix = "arn:aws:s3:::";
        if (resource.StartsWith(bucketPrefix, StringComparison.Ordinal) && resource.IndexOf('/', StringComparison.Ordinal) is var slash and >= 0)
        {
            return resource.Remove(slash + 1) + "*";
        }

        return ApiPermission.IsPrefix(resource) ? resource + "*" : resource;
    }

    /// <summary>
    /// Clears all recorded operations.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _operations.Clear();
        }
    }
}

/// <summary>
/// Represents an IAM policy statement.
/// </summary>
public sealed class IamStatement
{
    /// <summary>
    /// Gets or sets the effect of the statement (typically "Allow" or "Deny").
    /// </summary>
    public required string Effect { get; init; }

    /// <summary>
    /// Gets or sets the list of actions in the statement.
    /// </summary>
    public required IReadOnlyList<string> Actions { get; init; }

    /// <summary>
    /// Gets or sets the list of resource ARNs in the statement.
    /// </summary>
    public required IReadOnlyList<string> Resources { get; init; }
}
