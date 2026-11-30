using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the checks that add a vector index with UpdateTable and then delete it repeat in their own
/// helpers: the <c>_drop_table</c> that backs off while an index change holds the table, the
/// <c>_poll</c> with a growing pause, and the <c>_index</c> lookup by name.
/// </summary>
public static class DynamoDbVectorIndexChecks
{
    /// <summary>
    /// The checks' <c>_drop_table(ddb, table)</c>: DeleteTable up to ten times, waiting 5 seconds
    /// (doubling, at most 60) after each <c>ResourceInUseException</c>; gone is success.
    /// </summary>
    public static Func<Task> DropTableWhileIndexBusy(IAmazonDynamoDB ddb, string table) => async () =>
    {
        var pause = 5.0;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException" || attempt == 9)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 60.0);
        }
    };

    /// <summary>
    /// The checks' <c>_poll(read, settled, what)</c>: re-read every 2 seconds (growing by half, at
    /// most 20) until <paramref name="settled"/> holds; fails with
    /// <c>{what} within {budget}s; last read {value!r}</c> (the value shown by <paramref name="show"/>).
    /// </summary>
    public static async Task<T> Poll<T>(Func<Task<T>> read, Func<T, bool> settled, string what, Func<T, string> show, double budgetSeconds = 900.0)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(settled);
        ArgumentNullException.ThrowIfNull(show);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        var pause = 2.0;
        while (true)
        {
            var value = await read();
            if (settled(value))
            {
                return value;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{what} within {budgetSeconds:0.0}s; last read {show(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 1.5, 20.0);
        }
    }

    /// <summary>The checks' <c>_index()</c>: DescribeTable's vector index named <paramref name="index"/>, or null.</summary>
    public static async Task<VectorIndexDescription?> VectorIndexNamed(this IAmazonDynamoDB ddb, string table, string index)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        return ((await ddb.DescribeTableAsync(table)).Table.VectorIndexes ?? []).FirstOrDefault(v => v.IndexName == index);
    }

    /// <summary>
    /// An index that has left resource allocation (<c>Backfilling is True</c> or ACTIVE), which is
    /// when it can be deleted.
    /// </summary>
    public static bool LeftResourceAllocation(VectorIndexDescription? index) =>
        index is not null && (index.Backfilling == true || index.IndexStatus?.Value == "ACTIVE");

    /// <summary>
    /// Delete the vector index, then poll until DescribeTable lists none and the table is ACTIVE
    /// (the checks' closing <c>_poll</c>, failing with <c>{what} within ...</c>).
    /// </summary>
    public static async Task<TableDescription> DeleteVectorIndexAndAwait(this IAmazonDynamoDB ddb, string table, string index, string what)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            VectorIndexUpdates = [new VectorIndexUpdate { Delete = new DeleteVectorIndexAction { IndexName = index } }],
        });
        return await Poll(
            async () => (await ddb.DescribeTableAsync(table)).Table,
            t => t.VectorIndexes is not { Count: > 0 } && t.TableStatus?.Value == "ACTIVE",
            what,
            t => Py.Repr((t.TableStatus?.Value, (t.VectorIndexes ?? []).Select(v => v.IndexName).ToList())));
    }
}
