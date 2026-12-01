using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>One <c>ddb-gsi-*</c> record: (ContentId, TaskId, TaskStatus, CreationTime, AssignedTo, Priority, Description).</summary>
public sealed record GsiRow(
    string ContentId, string TaskId, string TaskStatus, long CreationTime, string AssignedTo, string Priority, string Description)
{
    /// <summary>The attribute a key schema names, as the row holds it (CreationTime as its digits).</summary>
    public string Value(string attribute) => attribute switch
    {
        "ContentId" => ContentId,
        "TaskId" => TaskId,
        "TaskStatus" => TaskStatus,
        "CreationTime" => CreationTime.ToString(CultureInfo.InvariantCulture),
        "AssignedTo" => AssignedTo,
        "Priority" => Priority,
        "Description" => Description,
        _ => throw new ArgumentOutOfRangeException(nameof(attribute), attribute, null),
    };
}

/// <summary>One of the six global indexes: its name, its HASH key, and its RANGE key if it has one.</summary>
public sealed record GsiIndex(string Name, (string Name, string Type) Hash, (string Name, string Type)? Range);

/// <summary>
/// The <c>ddb-gsi-*</c> checks' estate: an on-demand table keyed <c>ContentId</c> (S) HASH +
/// <c>TaskId</c> (S) RANGE with six global indexes (ALL projection), seeded with twenty records in
/// 25-item BatchWriteItems. Each record carries a distinct epoch-millis CreationTime, so the numeric
/// sort key is observable.
/// </summary>
public static class GsiEstate
{
    /// <summary>The twenty seeded records (<c>_RECORDS</c>).</summary>
    public static readonly IReadOnlyList<GsiRow> Records =
    [
        new("CONT001", "TASK001", "PENDING", 1700000001000, "user1@example.com", "HIGH", "Initial task 1"),
        new("CONT002", "TASK002", "IN_PROGRESS", 1700000002000, "user2@example.com", "MEDIUM", "Initial task 2"),
        new("CONT003", "TASK003", "COMPLETED", 1700000003000, "user3@example.com", "LOW", "Content review task"),
        new("CONT004", "TASK004", "PENDING", 1700000004000, "user4@example.com", "HIGH", "Security audit task"),
        new("CONT005", "TASK005", "IN_PROGRESS", 1700000005000, "user1@example.com", "MEDIUM", "Database optimization"),
        new("CONT006", "TASK006", "BLOCKED", 1700000006000, "user2@example.com", "HIGH", "API integration"),
        new("CONT007", "TASK007", "PENDING", 1700000007000, "user3@example.com", "LOW", "Documentation update"),
        new("CONT008", "TASK008", "IN_PROGRESS", 1700000008000, "user4@example.com", "MEDIUM", "Performance testing"),
        new("CONT009", "TASK009", "COMPLETED", 1700000009000, "user1@example.com", "HIGH", "Code review"),
        new("CONT010", "TASK010", "PENDING", 1700000010000, "user2@example.com", "MEDIUM", "UI enhancement"),
        new("CONT011", "TASK011", "IN_PROGRESS", 1700000011000, "user3@example.com", "HIGH", "Security patch"),
        new("CONT012", "TASK012", "BLOCKED", 1700000012000, "user4@example.com", "LOW", "Database backup"),
        new("CONT013", "TASK013", "COMPLETED", 1700000013000, "user1@example.com", "MEDIUM", "Load testing"),
        new("CONT014", "TASK014", "PENDING", 1700000014000, "user2@example.com", "HIGH", "Feature implementation"),
        new("CONT015", "TASK015", "IN_PROGRESS", 1700000015000, "user3@example.com", "LOW", "Bug fixing"),
        new("CONT016", "TASK016", "COMPLETED", 1700000016000, "user4@example.com", "MEDIUM", "User acceptance testing"),
        new("CONT017", "TASK017", "BLOCKED", 1700000017000, "user1@example.com", "HIGH", "Infrastructure upgrade"),
        new("CONT018", "TASK018", "PENDING", 1700000018000, "user2@example.com", "LOW", "Monitoring setup"),
        new("CONT019", "TASK019", "IN_PROGRESS", 1700000019000, "user3@example.com", "MEDIUM", "Data migration"),
        new("CONT020", "TASK020", "COMPLETED", 1700000020000, "user4@example.com", "HIGH", "Final deployment"),
    ];

    /// <summary>The six indexes the table declares, in declaration order (<c>_INDEXES</c>).</summary>
    public static readonly IReadOnlyList<GsiIndex> Indexes =
    [
        new("TaskStatus_CreationTime", ("TaskStatus", "S"), ("CreationTime", "N")),
        new("TaskId", ("TaskId", "S"), null),
        new("CreationTime", ("CreationTime", "N"), null),
        new("ContentIdOnly", ("ContentId", "S"), null),
        new("AssignedTo_TaskStatus", ("AssignedTo", "S"), ("TaskStatus", "S")),
        new("Priority_CreationTime", ("Priority", "S"), ("CreationTime", "N")),
    ];

    /// <summary>Every attribute that appears in a key schema, and only those: the six a create must declare (<c>_ATTRS</c>).</summary>
    public static readonly IReadOnlyList<(string Name, string Type)> Attrs =
    [
        ("ContentId", "S"), ("TaskId", "S"), ("TaskStatus", "S"), ("CreationTime", "N"), ("AssignedTo", "S"), ("Priority", "S"),
    ];

    /// <summary><c>_item(row)</c>: the record as a typed item.</summary>
    public static Dictionary<string, AttributeValue> ItemOf(GsiRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Item(
            ("ContentId", S(row.ContentId)),
            ("TaskId", S(row.TaskId)),
            ("TaskStatus", S(row.TaskStatus)),
            ("CreationTime", N(row.CreationTime.ToString(CultureInfo.InvariantCulture))),
            ("AssignedTo", S(row.AssignedTo)),
            ("Priority", S(row.Priority)),
            ("Description", S(row.Description)));
    }

    /// <summary>The table key of <paramref name="row"/>.</summary>
    public static Dictionary<string, AttributeValue> KeyOf(GsiRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Item(("ContentId", S(row.ContentId)), ("TaskId", S(row.TaskId)));
    }

    /// <summary>An index's key schema: HASH first, then RANGE if it has one.</summary>
    public static List<KeySchemaElement> KeySchemaOf(GsiIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        List<KeySchemaElement> schema = [new KeySchemaElement(index.Hash.Name, KeyType.HASH)];
        if (index.Range is { } range)
        {
            schema.Add(new KeySchemaElement(range.Name, KeyType.RANGE));
        }

        return schema;
    }

    /// <summary><c>_index_defs()</c>: the six indexes, each projecting ALL.</summary>
    public static List<GlobalSecondaryIndex> IndexDefs() =>
    [
        .. Indexes.Select(index => new GlobalSecondaryIndex
        {
            IndexName = index.Name,
            KeySchema = KeySchemaOf(index),
            Projection = new Projection { ProjectionType = ProjectionType.ALL },
        }),
    ];

    /// <summary>The attribute definitions <c>_ATTRS</c> spells out, minus any in <paramref name="leaveOut"/>.</summary>
    public static List<AttributeDefinition> AttributeDefinitions(params string[] leaveOut) =>
        [.. Attrs.Where(a => !leaveOut.Contains(a.Name)).Select(a => new AttributeDefinition(a.Name, new ScalarAttributeType(a.Type)))];

    /// <summary>The CreateTable request for the six-index table (no name: <see cref="CreateTable"/> mints one).</summary>
    public static CreateTableRequest TableRequest() => new()
    {
        KeySchema = [new KeySchemaElement("ContentId", KeyType.HASH), new KeySchemaElement("TaskId", KeyType.RANGE)],
        AttributeDefinitions = AttributeDefinitions(),
        BillingMode = BillingMode.PAY_PER_REQUEST,
        GlobalSecondaryIndexes = IndexDefs(),
    };

    /// <summary><c>_create_table(ctx, prefix)</c>: the six-index table, waited to ACTIVE, deleted at cleanup.</summary>
    public static Task<string> CreateTable(FidelityContext ctx, string check, string prefix, int maxAttempts = 250) =>
        SeededTable.Create(ctx, check, prefix, TableRequest(), maxAttempts);

    /// <summary><c>_seed(ctx, table, rows)</c>: BatchWriteItem in 25-item batches (the twenty records by default).</summary>
    public static Task Seed(FidelityContext ctx, string table, IEnumerable<GsiRow>? rows = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return SeededTable.SeedInBatches(ctx.Dynamo, table, (rows ?? Records).Select(ItemOf));
    }

    /// <summary>
    /// <c>_poll_index_count(ctx, table, index, want, timeout_s)</c>: a global index is written
    /// asynchronously, so its count is polled every 2 s until it reaches <paramref name="want"/>;
    /// returns the last count.
    /// </summary>
    public static Task<int> PollIndexCount(IAmazonDynamoDB ddb, string table, string index, int want, double timeoutSeconds = 120.0) =>
        SeededTable.Poll(() => SeededTable.Count(ddb, table, index), n => n == want, timeoutSeconds);
}
