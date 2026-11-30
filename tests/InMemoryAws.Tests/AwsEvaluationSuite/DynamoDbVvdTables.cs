using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the <c>vvd-*</c> family (the "table substrate" checks) inlines in every Python file: the
/// trajectory's on-demand table with a string <c>PK</c> hash and <c>SK</c> range key
/// (<c>_pk_sk_table</c>), and the <c>_drop</c> that retries DeleteTable while the table is still
/// CREATING or UPDATING.
/// </summary>
public static class VvdTables
{
    /// <summary>
    /// <c>_drop(ddb, name)</c>: DeleteTable up to 40 times, 3 seconds apart, while it answers
    /// <c>ResourceInUseException</c>; <c>ResourceNotFoundException</c> means already gone.
    /// </summary>
    public static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(name));
            if (error is null || error.Code == "ResourceNotFoundException")
            {
                return;
            }

            if (error.Code != "ResourceInUseException")
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw Fail($"table {name} still not deletable after repeated ResourceInUseException");
    }

    /// <summary>
    /// <c>_pk_sk_table</c>: CreateTable (string <c>PK</c> HASH, string <c>SK</c> RANGE, on demand,
    /// tagged with <paramref name="tags"/> when given), its <see cref="Drop"/> registered when
    /// <paramref name="registerCleanup"/>, then the <c>table_exists</c> waiter (2 s,
    /// <paramref name="maxAttempts"/>) and DescribeTable.
    /// </summary>
    public static async Task<TableDescription> PkSkTable(
        FidelityContext ctx, IAmazonDynamoDB ddb, string name, IEnumerable<(string Key, string Value)>? tags, int maxAttempts = 60, bool registerCleanup = true)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ddb);
        var request = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new("PK", ScalarAttributeType.S), new("SK", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH), new("SK", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
        };
        if (tags is not null)
        {
            request.Tags = [.. tags.Select(t => new Tag { Key = t.Key, Value = t.Value })];
        }

        await ddb.CreateTableAsync(request);
        if (registerCleanup)
        {
            ctx.OnCleanup(() => Drop(ddb, name));
        }

        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: maxAttempts);
        return (await ddb.DescribeTableAsync(name)).Table;
    }
}
