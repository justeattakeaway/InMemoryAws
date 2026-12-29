using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the checks that write to a table with a vector index repeat in their own helpers: the
/// one-index on-demand table, its wait and cleanup, and vectors as attribute values.
/// </summary>
public static class DynamoDbVectorWriteChecks
{
    /// <summary>
    /// CreateTable of an on-demand table keyed by the string <c>pk</c>, with one vector index on <c>emb</c>.
    /// </summary>
    public static Task<CreateTableResponse> CreateVectorTable(
        this IAmazonDynamoDB ddb, string table, string check, string index, int dimensions, string distanceFunction, Projection projection)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            VectorIndexes =
            [
                new VectorIndex
                {
                    IndexName = index,
                    VectorAttribute = new VectorAttributeDefinition { AttributeName = "emb" },
                    Dimensions = dimensions,
                    DistanceFunction = distanceFunction,
                    Projection = projection,
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = check }],
        });
    }

    /// <summary><c>[{"N": str(v)} for v in values]</c>.</summary>
    public static List<AttributeValue> SearchVector(params int[] values) =>
        [.. values.Select(v => N(v.ToString(CultureInfo.InvariantCulture)))];

    /// <summary>The checks' <c>_floats</c>: <c>{"L": [{"N": str(v)} for v in values]}</c>.</summary>
    public static AttributeValue Floats(params int[] values) => new() { L = SearchVector(values) };

    /// <summary>The checks' <c>_vector</c> and <c>_numbers</c>: <c>{"L": [{"N": v} for v in values]}</c>.</summary>
    public static AttributeValue Numbers(params string[] values) => L([.. values.Select(N)]);

    /// <summary>The checks' <c>_cap</c>: <c>max(5.0, min(wanted_s, ctx.time_left() - 30.0))</c>.</summary>
    public static double Cap(FidelityContext ctx, double wantedSeconds)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Math.Max(5.0, Math.Min(wantedSeconds, ctx.TimeLeftSeconds - 30.0));
    }

    /// <summary>
    /// The checks' <c>_drop_table</c>: delete the table, waiting out a CREATING state that refuses the
    /// delete, 1, 2, 4, ... seconds (at most 20) between eight attempts.
    /// </summary>
    public static Func<Task> DropTableWaitingOutCreation(IAmazonDynamoDB ddb, string name) => async () =>
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || attempt == 7)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1 << attempt, 20)));
        }
    };

    /// <summary>
    /// The checks' <c>_await_ready</c>: DescribeTable every 2 seconds until the table and every vector
    /// index (at least one) are ACTIVE, for up to <c>_cap(ctx, 300.0)</c>.
    /// </summary>
    public static async Task AwaitVectorTableReady(FidelityContext ctx, IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Cap(ctx, 300.0));
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            if (IsSettled(table))
            {
                return;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table or vector index not ACTIVE in time: {Statuses(table)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>Whether the table is ACTIVE and has vector indexes, all of them ACTIVE.</summary>
    public static bool IsSettled(TableDescription table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.TableStatus?.Value == "ACTIVE"
            && table.VectorIndexes is { Count: > 0 } indexes
            && indexes.All(i => i.IndexStatus?.Value == "ACTIVE");
    }

    /// <summary>A table's status and its vector indexes' names and statuses, for a failed wait's message.</summary>
    public static string Statuses(TableDescription table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return $"{Py.Repr(table.TableStatus)} with vector indexes {Py.Repr(IndexStatuses(table))}";
    }

    /// <summary><c>[(i.get("IndexName"), i.get("IndexStatus")) for i in table.get("VectorIndexes") or []]</c>.</summary>
    public static List<(string?, string?)> IndexStatuses(TableDescription table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. (table.VectorIndexes ?? []).Select(i => ((string?)i.IndexName, i.IndexStatus?.Value))];
    }
}
