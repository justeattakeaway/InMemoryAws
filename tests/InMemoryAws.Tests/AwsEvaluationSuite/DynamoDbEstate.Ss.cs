using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>One <c>ddb-ss-*</c> record: (id, timestamp, status, category, score, name, email).</summary>
public sealed record SsRow(string Id, string Timestamp, string Status, string Category, string Score, string Name, string Email);

/// <summary>
/// The <c>ddb-ss-*</c> checks' estate: an on-demand table keyed <c>id</c> (S) HASH +
/// <c>timestamp</c> (N) RANGE, seeded in one BatchWriteItem with five records, every one carrying
/// every attribute. Every expected set is derived from these records.
/// </summary>
public static class SsEstate
{
    /// <summary>The five seeded records (<c>_ROWS</c>).</summary>
    public static readonly IReadOnlyList<SsRow> Rows =
    [
        new("user-001", "1700000000", "active", "premium", "95", "John Doe", "john@example.com"),
        new("user-002", "1700000001", "inactive", "basic", "67", "Jane Smith", "jane@example.com"),
        new("user-003", "1700000002", "pending", "standard", "78", "Bob Wilson", "bob@example.com"),
        new("user-004", "1700000003", "suspended", "basic", "45", "Alice Brown", "alice@example.com"),
        new("user-005", "1700000004", "active", "premium", "92", "Charlie Davis", "charlie@example.com"),
    ];

    /// <summary>Every seeded id, sorted.</summary>
    public static List<string> AllIds => [.. Rows.Select(r => r.Id).Order(StringComparer.Ordinal)];

    /// <summary>The ids of the records <paramref name="predicate"/> holds for, sorted (the checks' <c>sorted(r[0] for r in _ROWS if ...)</c>).</summary>
    public static List<string> IdsWhere(Func<SsRow, bool> predicate) =>
        [.. Rows.Where(predicate).Select(r => r.Id).Order(StringComparer.Ordinal)];

    /// <summary><c>_item(row)</c>: score and the sort key are numbers, the rest strings.</summary>
    public static Dictionary<string, AttributeValue> ItemOf(SsRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Item(
            ("id", S(row.Id)), ("timestamp", N(row.Timestamp)), ("status", S(row.Status)),
            ("category", S(row.Category)), ("score", N(row.Score)), ("name", S(row.Name)),
            ("email", S(row.Email)));
    }

    /// <summary>The key of <paramref name="row"/>.</summary>
    public static Dictionary<string, AttributeValue> KeyOf(SsRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Item(("id", S(row.Id)), ("timestamp", N(row.Timestamp)));
    }

    /// <summary>
    /// <c>_seed(ctx, short, extra)</c>: a fresh table named <c>sim2real-ddbss-{short}-...</c>, keyed
    /// id + timestamp (N), seeded with the five records in one BatchWriteItem; <paramref name="extra"/>
    /// adds attributes by id. <paramref name="configure"/> adds to the CreateTable request (an index),
    /// and <paramref name="beforeSeed"/> runs between the table's creation and its seeding.
    /// </summary>
    public static async Task<string> Seed(
        FidelityContext ctx,
        string check,
        string shortName,
        IReadOnlyDictionary<string, Dictionary<string, AttributeValue>>? extra = null,
        Action<CreateTableRequest>? configure = null,
        Func<string, Task>? beforeSeed = null,
        double waiterDelaySeconds = 2,
        int waiterMaxAttempts = 250)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var ddb = ctx.Dynamo;
        var request = new CreateTableRequest
        {
            KeySchema = [new KeySchemaElement("id", KeyType.HASH), new KeySchemaElement("timestamp", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("timestamp", ScalarAttributeType.N),
            ],
        };
        configure?.Invoke(request);
        var name = FidelityContext.UniqueName($"sim2real-ddbss-{shortName}-");
        request.TableName = name;
        request.Tags = [new Tag { Key = "sim2real", Value = check }];
        request.BillingMode ??= BillingMode.PAY_PER_REQUEST;
        await ddb.CreateTableAsync(request);
        ctx.OnCleanup(() => ddb.DeleteTableAsync(name));
        await ddb.WaitForTableExists(name, delaySeconds: waiterDelaySeconds, maxAttempts: waiterMaxAttempts);
        if (beforeSeed is not null)
        {
            await beforeSeed(name);
        }

        var items = Rows.Select(r =>
        {
            var item = ItemOf(r);
            if (extra is not null && extra.TryGetValue(r.Id, out var more))
            {
                foreach (var (key, value) in more)
                {
                    item[key] = value;
                }
            }

            return item;
        });
        var resp = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = SeededTable.Puts(items) },
        });
        FidelityAssert.Ensure(
            resp.UnprocessedItems is not { Count: > 0 },
            $"seeding BatchWriteItem left {Py.Repr(resp.UnprocessedItems ?? [])} unprocessed");
        return name;
    }

    /// <summary><c>_ids(items)</c>: the sorted ids, as the list repr the checks print.</summary>
    public static string ListRepr(IEnumerable<string> ids) => Py.Repr(ids.ToList());
}
