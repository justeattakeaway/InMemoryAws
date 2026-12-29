using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the checks that search a vector index created with its table repeat in their own helpers:
/// the table with one vector index, the waits for it to be built and its items searchable, the
/// cleanups that wait for the build, and a search's item keys.
/// </summary>
public static class DynamoDbVectorFilterChecks
{
    /// <summary><c>[{"N": repr(float(v))} for v in values]</c>.</summary>
    public static List<AttributeValue> Floats(params double[] values) => [.. values.Select(v => N(Py.Repr(v)))];

    /// <summary><c>{"AttributeName": name, "SearchSchemaElementType": "INLINE_FILTER"}</c>.</summary>
    public static SearchSchemaElement InlineFilter(string name) => new() { AttributeName = name, SearchSchemaElementType = "INLINE_FILTER" };

    /// <summary><c>{"AttributeName": name, "SearchSchemaElementType": "HASH"}</c>.</summary>
    public static SearchSchemaElement PartitionKey(string name) => new() { AttributeName = name, SearchSchemaElementType = "HASH" };

    /// <summary>
    /// CreateTable of an on-demand table keyed by the first of <paramref name="attributes"/> (all of
    /// them its <c>AttributeDefinitions</c>), with one vector index.
    /// </summary>
    public static Task<CreateTableResponse> CreateVectorTable(
        this IAmazonDynamoDB ddb, string table, string tag, VectorIndex index, params (string Name, ScalarAttributeType Type)[] attributes)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(attributes);
        return ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement(attributes[0].Name, KeyType.HASH)],
            AttributeDefinitions = [.. attributes.Select(a => new AttributeDefinition(a.Name, a.Type))],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes = [index],
            Tags = [new Tag { Key = "sim2real", Value = tag }],
        });
    }

    /// <summary>
    /// The checks' <c>_cap</c>: seconds a wait may take, <paramref name="wantedSeconds"/> or what the
    /// budget leaves less <paramref name="reserve"/>, never below 5.
    /// </summary>
    public static double CapSeconds(FidelityContext ctx, double wantedSeconds, double reserve = 60.0)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(5.0, Math.Min(wantedSeconds, ctx.TimeLeftSeconds - reserve));
    }

    /// <summary>The checks' <c>_built</c>: the table and every one of its vector indexes (at least one) are ACTIVE.</summary>
    public static bool Built(TableDescription table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.TableStatus?.Value == "ACTIVE"
            && table.VectorIndexes is { Count: > 0 } indexes
            && indexes.TrueForAll(i => i.IndexStatus?.Value == "ACTIVE");
    }

    /// <summary>The table's status and its vector indexes' names and statuses, for a failed wait's message.</summary>
    public static string Statuses(TableDescription table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Py.Repr((table.TableStatus?.Value, (table.VectorIndexes ?? []).Select(i => (i.IndexName, i.IndexStatus?.Value)).ToList()));
    }

    /// <summary>
    /// DescribeTable every 2 seconds until the table is <see cref="Built"/>, failing with
    /// <paramref name="timedOut"/>(<see cref="Statuses"/>) once <paramref name="budgetSeconds"/> have passed.
    /// </summary>
    public static async Task AwaitBuilt(this IAmazonDynamoDB ddb, string table, double budgetSeconds, Func<string, string> timedOut)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(timedOut);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            if (Built(desc))
            {
                return;
            }

            Ensure(FidelityTime.UtcNow < deadline, timedOut(Statuses(desc)));
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The checks' cleanup that waits for the vector index to finish building (at most
    /// <see cref="CapSeconds"/> of 300), deletes the table, then waits until it is gone.
    /// </summary>
    public static Func<Task> DropTableWhenBuilt(FidelityContext ctx, IAmazonDynamoDB ddb, string name, string timedOut) => async () =>
    {
        try
        {
            await ddb.AwaitBuilt(name, CapSeconds(ctx, 300.0), statuses => $"{timedOut}: {statuses}");
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    };

    /// <summary>
    /// The checks' cleanup that retries DeleteTable while the table is in use, up to
    /// <paramref name="attempts"/> times waiting 1, 2, 4, ... (at most <paramref name="maxPause"/>)
    /// seconds, then (when <paramref name="waitMaxAttempts"/> is set) waits until the table is gone.
    /// </summary>
    public static Func<Task> DropTableOnceAccepted(
        IAmazonDynamoDB ddb, string table, int attempts, double maxPause, int waitMaxAttempts = 0) => async () =>
    {
        for (var attempt = 0; ; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
            if (error is null)
            {
                break;
            }

            if (error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || attempt == attempts - 1)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), maxPause)));
        }

        if (waitMaxAttempts > 0)
        {
            await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: waitMaxAttempts);
        }
    };

    /// <summary>The checks' <c>_index_status</c>: the table's status and each of its vector indexes'.</summary>
    public static async Task<(string? Table, List<string?> VectorIndexes)> IndexStatus(this IAmazonDynamoDB ddb, string table)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var desc = (await ddb.DescribeTableAsync(table)).Table;
        return (desc.TableStatus?.Value, [.. (desc.VectorIndexes ?? []).Select(v => v.IndexStatus?.Value)]);
    }

    /// <summary>
    /// The checks' <c>_poll</c>: call <paramref name="read"/> every second until <paramref name="done"/>
    /// holds on its answer; fails with <c>{what} not reached in {budget}s; last read {got!r}</c>.
    /// </summary>
    public static async Task<T> PollEverySecond<T>(Func<Task<T>> read, Func<T, bool> done, double budgetSeconds, string what)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(done);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var got = await read();
            if (done(got))
            {
                return got;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{what} not reached in {budgetSeconds:0}s; last read {Py.Repr(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary><c>[r["Item"][key]["S"] for r in ddb.search_vectors(...)["SearchResults"]]</c>.</summary>
    public static async Task<List<string>> SearchedKeys(this IAmazonDynamoDB ddb, SearchVectorsRequest request, string key)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return [.. ((await ddb.SearchVectorsAsync(request)).SearchResults ?? []).Select(r => r.Item[key].S)];
    }
}
