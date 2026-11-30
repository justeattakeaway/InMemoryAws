using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>One <c>ddb-wf-*</c> item: (id, timestamp, workflowId, status); a null workflowId leaves the attribute out.</summary>
public sealed record WfRow(string Id, string Timestamp, string? WorkflowId, string Status);

/// <summary>
/// The <c>ddb-wf-*</c> checks' estate: an on-demand table keyed <c>id</c> (S) HASH +
/// <c>timestamp</c> (S) RANGE, often with a <c>WorkflowIndex</c> global index on <c>workflowId</c>,
/// seeded with three workflow items by PutItem, one at a time. Every expected value is derived
/// from the items.
/// </summary>
public static class WfEstate
{
    /// <summary>The global index most checks declare (<c>_INDEX</c>).</summary>
    public const string WfIndex = "WorkflowIndex";

    /// <summary>The three seeded items (<c>_ITEMS</c>).</summary>
    public static readonly IReadOnlyList<WfRow> Rows =
    [
        new("web-001", "2024-01-15T10:00:00Z", "wf-alpha", "completed"),
        new("web-002", "2024-01-15T11:30:00Z", "wf-beta", "processing"),
        new("web-003", "2024-01-15T12:45:00Z", "wf-alpha", "completed"),
    ];

    /// <summary>One typed workflow item; a row without a workflowId has no such attribute at all.</summary>
    public static Dictionary<string, AttributeValue> ItemOf(WfRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var item = Item(("id", S(row.Id)), ("timestamp", S(row.Timestamp)));
        if (row.WorkflowId is not null)
        {
            item["workflowId"] = S(row.WorkflowId);
        }

        item["status"] = S(row.Status);
        return item;
    }

    /// <summary>The composite key of <paramref name="row"/>.</summary>
    public static Dictionary<string, AttributeValue> KeyOf(WfRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Item(("id", S(row.Id)), ("timestamp", S(row.Timestamp)));
    }

    /// <summary>A global index keyed on <c>workflowId</c> alone, with <paramref name="projection"/>.</summary>
    public static GlobalSecondaryIndex WorkflowIndex(ProjectionType projection, string name = WfIndex) => new()
    {
        IndexName = name,
        KeySchema = [new KeySchemaElement("workflowId", KeyType.HASH)],
        Projection = new Projection { ProjectionType = projection },
    };

    /// <summary>
    /// The CreateTable request: id (S) HASH + timestamp (S) RANGE, on demand; with indexes it
    /// declares <c>workflowId</c> (S) too.
    /// </summary>
    public static CreateTableRequest TableRequest(params GlobalSecondaryIndex[] indexes)
    {
        var request = new CreateTableRequest
        {
            KeySchema = [new KeySchemaElement("id", KeyType.HASH), new KeySchemaElement("timestamp", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("timestamp", ScalarAttributeType.S),
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        };
        if (indexes.Length > 0)
        {
            request.AttributeDefinitions.Add(new AttributeDefinition("workflowId", ScalarAttributeType.S));
            request.GlobalSecondaryIndexes = [.. indexes];
        }

        return request;
    }

    /// <summary>
    /// The checks' table: the <see cref="TableRequest"/> under a name minted from
    /// <paramref name="prefix"/>, tagged, deleted at cleanup and waited to ACTIVE.
    /// </summary>
    public static Task<string> MakeTable(FidelityContext ctx, string check, string prefix, params GlobalSecondaryIndex[] indexes) =>
        SeededTable.Create(ctx, check, prefix, TableRequest(indexes));

    /// <summary>The checks' seeding loop: one PutItem per row.</summary>
    public static async Task PutAll(IAmazonDynamoDB ddb, string table, IEnumerable<WfRow>? rows = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        foreach (var row in rows ?? Rows)
        {
            await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = ItemOf(row) });
        }
    }

    /// <summary>The checks' <c>_seed(ctx)</c>: <see cref="MakeTable"/>, then <see cref="PutAll"/>.</summary>
    public static async Task<string> Seed(
        FidelityContext ctx, string check, string prefix, IEnumerable<WfRow>? rows = null, params GlobalSecondaryIndex[] indexes)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var name = await MakeTable(ctx, check, prefix, indexes);
        await PutAll(ctx.Dynamo, name, rows);
        return name;
    }

    /// <summary>
    /// <c>_poll_index(ctx, table, index, want)</c>: a global index is written asynchronously, so its
    /// <c>Select=COUNT</c> scan is polled every 2 s for 120 s until it holds <paramref name="want"/>
    /// items; raises when it never does.
    /// </summary>
    public static Task<int> PollIndex(IAmazonDynamoDB ddb, string table, string index, int want)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return SeededTable.Poll(
            async () => (await ddb.ScanAsync(new ScanRequest { TableName = table, IndexName = index, Select = Select.COUNT })).Count ?? 0,
            n => n == want,
            timeoutSeconds: 120.0,
            failure: last => $"index {Py.Repr(index)} held {last} items, expected {want} within 120s");
    }

    /// <summary>
    /// <c>_read_all(ctx, table)</c>: every item, from a paginated strongly consistent Scan, as
    /// {(id, timestamp): (workflowId, status)}.
    /// </summary>
    public static async Task<Dictionary<(string Id, string Timestamp), (string WorkflowId, string Status)>> ReadAll(IAmazonDynamoDB ddb, string table)
    {
        var pages = await SeededTable.ScanAll(ddb, table);
        var state = new Dictionary<(string Id, string Timestamp), (string WorkflowId, string Status)>();
        foreach (var item in pages.Items)
        {
            state[(item["id"].S, item["timestamp"].S)] = (item["workflowId"].S, item["status"].S);
        }

        return state;
    }

    /// <summary>The <see cref="ReadAll"/> state the checks' rows declare: <c>{(i, t): (w, s) for i, t, w, s in _ITEMS}</c>.</summary>
    public static Dictionary<(string Id, string Timestamp), (string WorkflowId, string Status)> Declared(IEnumerable<WfRow>? rows = null) =>
        (rows ?? Rows).ToDictionary(r => (r.Id, r.Timestamp), r => (r.WorkflowId ?? string.Empty, r.Status));

    /// <summary>Two <see cref="ReadAll"/> states are equal: the same keys, each with the same value.</summary>
    public static bool SameState(
        IReadOnlyDictionary<(string Id, string Timestamp), (string WorkflowId, string Status)> a,
        IReadOnlyDictionary<(string Id, string Timestamp), (string WorkflowId, string Status)> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);
    }

    /// <summary>A <see cref="ReadAll"/> state's Python repr: <c>{('web-001', 't'): ('wf-alpha', 'completed')}</c>.</summary>
    public static string StateRepr(IEnumerable<KeyValuePair<(string Id, string Timestamp), (string WorkflowId, string Status)>> state) =>
        "{" + string.Join(", ", state.Select(kv =>
            $"({Py.Repr(kv.Key.Id)}, {Py.Repr(kv.Key.Timestamp)}): ({Py.Repr(kv.Value.WorkflowId)}, {Py.Repr(kv.Value.Status)})")) + "}";

    /// <summary>A key schema as boto3 returns it: <c>[{'AttributeName': 'id', 'KeyType': 'HASH'}, ...]</c>.</summary>
    public static List<Dictionary<string, object?>> KeySchemaOf(IEnumerable<KeySchemaElement>? schema) =>
        [.. (schema ?? []).Select(k => new Dictionary<string, object?> { ["AttributeName"] = k.AttributeName, ["KeyType"] = k.KeyType?.Value })];

    /// <summary>A projection as boto3 returns it: ProjectionType, and NonKeyAttributes only when present.</summary>
    public static Dictionary<string, object?> ProjectionOf(Projection projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        var shape = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (projection.ProjectionType is not null)
        {
            shape["ProjectionType"] = projection.ProjectionType.Value;
        }

        if (projection.NonKeyAttributes is not null)
        {
            shape["NonKeyAttributes"] = projection.NonKeyAttributes;
        }

        return shape;
    }

    /// <summary>An item's attribute names, sorted (Python's <c>sorted(item)</c>).</summary>
    public static List<string> Shape(Dictionary<string, AttributeValue> item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return [.. item.Keys.Order(StringComparer.Ordinal)];
    }

    /// <summary>The items' shapes (<c>[sorted(i) for i in items]</c>) as their Python repr.</summary>
    public static string ShapesRepr(IEnumerable<Dictionary<string, AttributeValue>>? items) =>
        Py.Repr((items ?? []).Select(Shape).ToList());

    /// <summary>Every item's shape is exactly <paramref name="attributes"/>, and there are <paramref name="count"/> of them.</summary>
    public static bool AllShaped(IReadOnlyCollection<Dictionary<string, AttributeValue>>? items, int count, params string[] attributes) =>
        items is not null && items.Count == count && items.All(i => Shape(i).SequenceEqual(attributes));
}
