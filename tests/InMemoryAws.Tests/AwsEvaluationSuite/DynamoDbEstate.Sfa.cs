using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>ddb-sfa-*</c> checks' estate: an on-demand table keyed <c>id</c> (S) HASH +
/// <c>timestamp</c> (N) RANGE, seeded in one BatchWriteItem with six items, of which exactly three
/// (two <c>active</c>, one <c>inactive</c>) carry the sparse <c>status</c> attribute. Every expected
/// set is derived from these items.
/// </summary>
public static class SfaEstate
{
    /// <summary>The sparse attribute (<c>_ATTR</c>). A DynamoDB reserved word, which is why every expression aliases it.</summary>
    public const string Attr = "status";

    /// <summary>The seed (<c>_SEED_ITEMS</c>), fresh on each call.</summary>
    public static Dictionary<string, AttributeValue>[] SeedItems() =>
    [
        Item(("id", S("user-001")), ("timestamp", N("1700000000")), ("status", S("active")),
            ("category", S("premium")), ("score", N("95")), ("name", S("John Doe")),
            ("email", S("john@example.com"))),
        Item(("id", S("user-002")), ("timestamp", N("1700000001")), ("status", S("inactive")),
            ("category", S("basic")), ("score", N("67")), ("name", S("Jane Smith")),
            ("email", S("jane@example.com"))),
        Item(("id", S("user-003")), ("timestamp", N("1700000002")), ("status", S("active")),
            ("category", S("premium")), ("score", N("88")), ("name", S("Bob Wilson")),
            ("email", S("bob@example.com"))),
        Item(("id", S("website-001")), ("timestamp", N("1700000003")), ("category", S("websites")),
            ("score", N("70")), ("name", S("website1.com"))),
        Item(("id", S("website-002")), ("timestamp", N("1700000004")), ("category", S("websites")),
            ("score", N("50")), ("name", S("website2.com"))),
        Item(("id", S("website-003")), ("timestamp", N("1700000005")), ("category", S("websites")),
            ("score", N("72")), ("name", S("website3.com"))),
    ];

    /// <summary>Derived from the seed: the ids that carry the attribute (<c>_WITH</c>).</summary>
    public static readonly IReadOnlyList<string> With =
        [.. SeedItems().Where(i => i.ContainsKey(Attr)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    /// <summary>Derived from the seed: the ids that do not carry the attribute (<c>_WITHOUT</c>).</summary>
    public static readonly IReadOnlyList<string> Without =
        [.. SeedItems().Where(i => !i.ContainsKey(Attr)).Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    /// <summary>Derived from the seed: every id (<c>_ALL</c>).</summary>
    public static readonly IReadOnlyList<string> All = [.. SeedItems().Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    /// <summary>
    /// <c>_make_table(ctx, label)</c>: an on-demand table keyed id (S) HASH + timestamp (N) RANGE,
    /// named <c>sim2real-ddbsfa-{label}-...</c>.
    /// </summary>
    public static Task<string> MakeTable(FidelityContext ctx, string check, string label, int maxAttempts = 250) =>
        SeededTable.Create(ctx, check, $"sim2real-ddbsfa-{label}-", new CreateTableRequest
        {
            KeySchema = [new KeySchemaElement("id", KeyType.HASH), new KeySchemaElement("timestamp", KeyType.RANGE)],
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("timestamp", ScalarAttributeType.N),
            ],
        }, maxAttempts);

    /// <summary><c>_seed(ctx, name, items)</c>: the items (the seed by default) in one BatchWriteItem.</summary>
    public static Task Seed(FidelityContext ctx, string name, IEnumerable<Dictionary<string, AttributeValue>>? items = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return SeededTable.SeedInOneBatch(ctx.Dynamo, name, items ?? SeedItems());
    }

    /// <summary><c>_scan(ddb, name, **kwargs)</c>: every page of a strongly consistent Scan.</summary>
    public static Task<ScanPages> Scan(IAmazonDynamoDB ddb, string name, Action<ScanRequest>? configure = null) =>
        SeededTable.ScanAll(ddb, name, configure);

    /// <summary>The control every rejection check runs: <c>attribute_exists(#a)</c> with <c>#a</c> = <see cref="Attr"/>.</summary>
    public static Task<ScanPages> ScanExists(IAmazonDynamoDB ddb, string name) =>
        SeededTable.ScanAll(ddb, name, r =>
        {
            r.FilterExpression = "attribute_exists(#a)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
        });

    /// <summary>
    /// The checks' <c>pq(where)</c>: every page of a strongly consistent
    /// <c>SELECT * FROM "{name}" WHERE {where}</c>, as sorted ids.
    /// </summary>
    public static async Task<List<string>> PartiQLIds(IAmazonDynamoDB ddb, string name, string where)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var items = new List<Dictionary<string, AttributeValue>>();
        string? token = null;
        while (true)
        {
            var page = await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"SELECT * FROM \"{name}\" WHERE {where}",
                ConsistentRead = true,
                NextToken = token,
            });
            items.AddRange(page.Items ?? []);
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return SeededTable.Ids(items);
            }
        }
    }
}
