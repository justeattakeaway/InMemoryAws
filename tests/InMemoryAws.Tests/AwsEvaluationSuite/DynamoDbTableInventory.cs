using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the table-inventory family (<c>ddb-ltr-*</c>) inlines in every Python file: the one-key table
/// (<c>_create</c>, on demand or at 5/5 provisioned), its teardown (<c>_drop</c>: wait out
/// <c>CREATING</c>, clear deletion protection, delete past a pending policy update), <c>_active</c>,
/// <c>_error</c>, <c>_poll</c> and <c>_other_region</c>.
/// </summary>
public static class TableInventory
{
    /// <summary>
    /// <c>_create(ctx, ddb, name, provisioned=..., **extra)</c>: a table keyed on <c>id</c>, tagged with
    /// the check (unless <paramref name="check"/> is null), its delete registered straight after.
    /// </summary>
    public static async Task<CreateTableResponse> Create(
        FidelityContext ctx, IAmazonDynamoDB ddb, string? check, string name, bool provisioned = false, Action<CreateTableRequest>? extra = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ddb);
        var request = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
        };
        if (check is not null)
        {
            request.Tags = [new Tag { Key = "sim2real", Value = check }];
        }

        if (provisioned)
        {
            request.BillingMode = BillingMode.PROVISIONED;
            request.ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 5, WriteCapacityUnits = 5 };
        }
        else
        {
            request.BillingMode = BillingMode.PAY_PER_REQUEST;
        }

        extra?.Invoke(request);
        var response = await ddb.CreateTableAsync(request);
        ctx.OnCleanup(() => Drop(ddb, name));
        return response;
    }

    /// <summary>
    /// <c>_drop(ddb, name)</c>: a table already DELETING or gone is done; otherwise wait for it to be
    /// ACTIVE, clear deletion protection, and delete it, retrying past a pending policy update.
    /// </summary>
    public static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        try
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            if (table.TableStatus == TableStatus.DELETING)
            {
                return;
            }

            if (table.TableStatus != TableStatus.ACTIVE)
            {
                await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            }

            if (table.DeletionProtectionEnabled == true)
            {
                await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = name, DeletionProtectionEnabled = false });
                await Poll(
                    async () => (await ddb.DescribeTableAsync(name)).Table,
                    t => t.DeletionProtectionEnabled == false,
                    description: $"deletion protection on {name} cleared");
            }

            await Poll(
                async () =>
                {
                    try
                    {
                        await ddb.DeleteTableAsync(name);
                        return true;
                    }
                    catch (ResourceInUseException)
                    {
                        return false;
                    }
                },
                ok => ok,
                description: $"DeleteTable on {name} past any pending policy mutation");
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    /// <summary><c>_active(ddb, name)</c>: the <c>table_exists</c> waiter (2 s, 90 attempts), then DescribeTable.</summary>
    public static async Task<TableDescription> Active(IAmazonDynamoDB ddb, string name)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return (await ddb.DescribeTableAsync(name)).Table;
    }

    /// <summary><c>_error(fn)</c>: the (code, message) fn() raises; a failed check when it succeeds (real AWS rejects it).</summary>
    public static async Task<(string? Code, string? Message)> Error(Func<Task> call)
    {
        var error = await FidelityContext.CaptureError(call) ?? throw Fail("the call succeeded; real AWS rejects it");
        return (error.Code, error.Message);
    }

    /// <summary><c>_poll(probe, predicate, timeout_s=120.0, interval_s=2.0, description=...)</c>, on the check's clock.</summary>
    public static async Task<T> Poll<T>(
        Func<Task<T>> probe, Func<T, bool> predicate, double timeoutSeconds = 120.0, double intervalSeconds = 2.0, string description = "condition")
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var clock = FidelityTime.StartNew();
        var last = default(T);
        while (clock.Elapsed.TotalSeconds < timeoutSeconds)
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalSeconds));
        }

        throw Fail($"{description} not met within {timeoutSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}s. Last result: {Py.Repr(last)}");
    }

    /// <summary><c>_other_region(ctx)</c>: us-east-1, unless the check already runs there.</summary>
    public static string OtherRegion(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Region != "us-east-1" ? "us-east-1" : "us-west-2";
    }

    /// <summary>The names in one ListTables page that start with <paramref name="prefix"/>.</summary>
    public static async Task<List<string>> ListedUnder(IAmazonDynamoDB ddb, string prefix, string? exclusiveStart = null, int? limit = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = exclusiveStart, Limit = limit });
        return [.. (page.TableNames ?? []).Where(n => n.StartsWith(prefix, StringComparison.Ordinal))];
    }

    /// <summary>Every table name in the client's region, following <c>LastEvaluatedTableName</c>.</summary>
    public static async Task<List<string>> ListAll(IAmazonDynamoDB ddb, string? exclusiveStart = null)
    {
        ArgumentNullException.ThrowIfNull(ddb);
        var names = new List<string>();
        var start = exclusiveStart;
        while (true)
        {
            var page = await ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = start });
            names.AddRange(page.TableNames ?? []);
            if (string.IsNullOrEmpty(page.LastEvaluatedTableName))
            {
                return names;
            }

            start = page.LastEvaluatedTableName;
        }
    }
}
