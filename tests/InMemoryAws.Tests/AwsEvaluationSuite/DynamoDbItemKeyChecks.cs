using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the checks that address items by the wrong key, and read global and local indexes, repeat
/// in their own helpers: waiting for a table and its global indexes to be ACTIVE, and the cleanup
/// that waits for a table to settle before deleting it.
/// </summary>
public static class DynamoDbItemKeyChecks
{
    /// <summary>
    /// The checks' <c>_await_active</c>: DescribeTable every <paramref name="intervalSeconds"/> until the
    /// table and every global secondary index are ACTIVE (a table not visible yet counts as not
    /// active), failing with <paramref name="timedOut"/>(last table status) once
    /// <paramref name="budgetSeconds"/> have passed.
    /// </summary>
    public static async Task<TableDescription> AwaitTableAndIndexesActive(
        this IAmazonDynamoDB ddb,
        string name,
        double budgetSeconds,
        Func<string?, string> timedOut,
        double intervalSeconds = 1)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        ArgumentNullException.ThrowIfNull(timedOut);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            string? status;
            var indexesActive = true;
            TableDescription? table = null;
            try
            {
                table = (await ddb.DescribeTableAsync(name)).Table;
                status = table.TableStatus?.Value;
                indexesActive = (table.GlobalSecondaryIndexes ?? []).All(ix => ix.IndexStatus?.Value == "ACTIVE");
            }
            catch (ResourceNotFoundException)
            {
                status = "NOT_VISIBLE";
            }

            if (status == "ACTIVE" && indexesActive)
            {
                return table!;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail(timedOut(status));
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    /// <summary>A key schema as boto3 hands it back: <c>[{"AttributeName": ..., "KeyType": ...}]</c>.</summary>
    public static List<Dictionary<string, object?>>? Shown(List<KeySchemaElement>? keySchema) =>
        keySchema?.Select(k => new Dictionary<string, object?> { ["AttributeName"] = k.AttributeName, ["KeyType"] = k.KeyType?.Value }).ToList();

    /// <summary>A projection as boto3 hands it back: only the members present.</summary>
    public static Dictionary<string, object?>? Shown(Projection? projection)
    {
        if (projection is null)
        {
            return null;
        }

        var shown = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (projection.ProjectionType is not null)
        {
            shown["ProjectionType"] = projection.ProjectionType.Value;
        }

        if (projection.NonKeyAttributes is not null)
        {
            shown["NonKeyAttributes"] = projection.NonKeyAttributes;
        }

        return shown;
    }

    /// <summary>A ConsumedCapacity as boto3 hands it to the check: a dict of its present members.</summary>
    public static Dictionary<string, object?>? Shown(ConsumedCapacity? cc)
    {
        if (cc is null)
        {
            return null;
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (cc.TableName is not null)
        {
            result["TableName"] = cc.TableName;
        }

        if (cc.CapacityUnits is not null)
        {
            result["CapacityUnits"] = cc.CapacityUnits;
        }

        if (cc.ReadCapacityUnits is not null)
        {
            result["ReadCapacityUnits"] = cc.ReadCapacityUnits;
        }

        if (cc.WriteCapacityUnits is not null)
        {
            result["WriteCapacityUnits"] = cc.WriteCapacityUnits;
        }

        if (cc.Table is not null)
        {
            result["Table"] = Shown(cc.Table);
        }

        if (cc.LocalSecondaryIndexes is not null)
        {
            result["LocalSecondaryIndexes"] = cc.LocalSecondaryIndexes.ToDictionary(e => e.Key, e => (object?)Shown(e.Value), StringComparer.Ordinal);
        }

        if (cc.GlobalSecondaryIndexes is not null)
        {
            result["GlobalSecondaryIndexes"] = cc.GlobalSecondaryIndexes.ToDictionary(e => e.Key, e => (object?)Shown(e.Value), StringComparer.Ordinal);
        }

        return result;
    }

    /// <summary>A Capacity as boto3 hands it to the check: a dict of its present members.</summary>
    public static Dictionary<string, object?>? Shown(Capacity? capacity)
    {
        if (capacity is null)
        {
            return null;
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (capacity.ReadCapacityUnits is not null)
        {
            result["ReadCapacityUnits"] = capacity.ReadCapacityUnits;
        }

        if (capacity.WriteCapacityUnits is not null)
        {
            result["WriteCapacityUnits"] = capacity.WriteCapacityUnits;
        }

        if (capacity.CapacityUnits is not null)
        {
            result["CapacityUnits"] = capacity.CapacityUnits;
        }

        return result;
    }

    /// <summary>
    /// The checks' <c>_drop_table</c> that waits for the table to leave CREATING or UPDATING (every
    /// second, for at most <paramref name="budgetSeconds"/>), deletes it when ACTIVE, then waits with
    /// <c>table_not_exists</c> (2-second delay). A table already gone is fine.
    /// </summary>
    public static Func<Task> DropTableWhenSettled(IAmazonDynamoDB ddb, string name, double budgetSeconds = 300, int maxAttempts = 90) => async () =>
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        string? status;
        while (true)
        {
            try
            {
                status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (status is "ACTIVE" or "DELETING")
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {Py.Repr(name)} stayed {status} for {budgetSeconds}s; not deleted");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        if (status == "ACTIVE")
        {
            try
            {
                await ddb.DeleteTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: maxAttempts);
    };
}
