using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>ddb-frc-*</c> checks' estate: an on-demand table keyed <c>id</c> (S) HASH, optionally with
/// a global index <c>by-tag</c> on <c>tag</c>, seeded in one BatchWriteItem with three items: two
/// with an EMPTY <c>tag</c> string and a positive <c>ResolvedAt</c>, one tagged <c>active</c> with
/// <c>ResolvedAt</c> 0. Every expected count is derived from these items.
/// </summary>
public static class FrcEstate
{
    /// <summary>The global index <c>MakeTable(gsiOnTag: true)</c> adds, keyed on <c>tag</c>.</summary>
    public const string IndexName = "by-tag";

    /// <summary>The filter under test: empty tag and a positive ResolvedAt.</summary>
    public const string Filter = "tag = :empty_tag AND ResolvedAt > :zero";

    /// <summary>The seed (<c>_SEED_ITEMS</c>), fresh on each call.</summary>
    public static Dictionary<string, AttributeValue>[] SeedItems() =>
    [
        Item(("id", S("item1")), ("tag", S("")), ("ResolvedAt", N("1640995200"))),
        Item(("id", S("item2")), ("tag", S("")), ("ResolvedAt", N("1672531200"))),
        Item(("id", S("item3")), ("tag", S("active")), ("ResolvedAt", N("0"))),
    ];

    /// <summary>The filter's values (<c>_VALUES</c>), fresh on each call.</summary>
    public static Dictionary<string, AttributeValue> Values() => Item((":empty_tag", S("")), (":zero", N("0")));

    /// <summary>Derived from the seed: the ids the filter selects (<c>_MATCH</c>).</summary>
    public static readonly IReadOnlyList<string> Match =
    [
        .. SeedItems()
            .Where(i => i["tag"].S.Length == 0 && decimal.Parse(i["ResolvedAt"].N, System.Globalization.CultureInfo.InvariantCulture) > 0)
            .Select(i => i["id"].S)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Derived from the seed: the ids the filter does not select (<c>_REST</c>).</summary>
    public static readonly IReadOnlyList<string> Rest =
        [.. SeedItems().Select(i => i["id"].S).Where(id => !Match.Contains(id)).Order(StringComparer.Ordinal)];

    /// <summary>Derived from the seed: every id (<c>_ALL</c>).</summary>
    public static readonly IReadOnlyList<string> All = [.. SeedItems().Select(i => i["id"].S).Order(StringComparer.Ordinal)];

    /// <summary>
    /// <c>_make_table(ctx, label, gsi_on_tag)</c>: an on-demand table with an <c>id</c> (S) hash key
    /// named <c>sim2real-ddbfrc-{label}-...</c>, optionally with the <c>by-tag</c> index (ALL projection).
    /// </summary>
    public static Task<string> MakeTable(FidelityContext ctx, string check, string label, bool gsiOnTag = false)
    {
        var request = new CreateTableRequest
        {
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
        };
        if (gsiOnTag)
        {
            request.AttributeDefinitions.Add(new AttributeDefinition("tag", ScalarAttributeType.S));
            request.GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = IndexName,
                    KeySchema = [new KeySchemaElement("tag", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ];
        }

        return SeededTable.Create(ctx, check, $"sim2real-ddbfrc-{label}-", request);
    }

    /// <summary><c>_seed(ctx, name, items)</c>: the items (the seed by default) in one BatchWriteItem.</summary>
    public static Task Seed(FidelityContext ctx, string name, IEnumerable<Dictionary<string, AttributeValue>>? items = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return SeededTable.SeedInOneBatch(ctx.Dynamo, name, items ?? SeedItems());
    }

    /// <summary><c>_scan(ddb, name, **kwargs)</c>: every page of a strongly consistent Scan.</summary>
    public static Task<ScanPages> Scan(IAmazonDynamoDB ddb, string name, Action<ScanRequest>? configure = null) =>
        SeededTable.ScanAll(ddb, name, configure);

    /// <summary><c>_scan(ddb, name, FilterExpression=_FILTER, ExpressionAttributeValues=_VALUES, **kwargs)</c>.</summary>
    public static Task<ScanPages> ScanFiltered(IAmazonDynamoDB ddb, string name, Action<ScanRequest>? configure = null) =>
        SeededTable.ScanAll(ddb, name, request =>
        {
            request.FilterExpression = Filter;
            request.ExpressionAttributeValues = Values();
            configure?.Invoke(request);
        });

    /// <summary>
    /// The ids the <c>by-tag</c> index returns for <paramref name="tag"/>, re-queried every
    /// <paramref name="intervalSeconds"/> until they equal <paramref name="want"/> or
    /// <paramref name="timeoutSeconds"/> pass (a global index is read eventually consistent only).
    /// </summary>
    public static Task<List<string>> IndexIdsUntil(
        IAmazonDynamoDB ddb, string name, string tag, IReadOnlyList<string> want, double timeoutSeconds, double intervalSeconds) =>
        SeededTable.Poll(
            async () => SeededTable.Ids((await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = IndexName,
                KeyConditionExpression = "tag = :t",
                ExpressionAttributeValues = Item((":t", S(tag))),
            })).Items),
            got => got.SequenceEqual(want),
            timeoutSeconds,
            intervalSeconds);
}
