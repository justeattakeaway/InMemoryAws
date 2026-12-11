// Translated from behavioral/dynamodb/check_table_recreated_under_a_deleted_name_starts_with_no_items.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.table-recreated-under-a-deleted-name-starts-with-no-items</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class TableRecreatedUnderADeletedNameStartsWithNoItems
{
    private const string Check = "table-recreated-under-a-deleted-name-starts-with-no-items";

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>
    /// A table deleted with items in it and created again under the same name is a new, empty table:
    /// no old item reads back, and only what is written to the new table is there.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DeleteTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.table-recreated-under-a-deleted-name-starts-with-no-items")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rcnm-");

        await ddb.CreateTableAsync(Shape(table));
        ctx.OnCleanup(() => Remove(ddb, table));
        var firstId = (await Active(ctx, ddb, table)).TableId;
        Ensure(Uuid().IsMatch(firstId), $"the first table's TableId is not a UUID: {Py.Repr(firstId)}");

        string[] old = ["alpha", "beta", "gamma"];
        foreach (var pk in old)
        {
            await Soon(() => ddb.PutItemAsync(table, Item(("pk", S(pk)), ("gen", S("first")))));
        }

        var firstKeys = await Keys(ddb, table);
        Ensure(firstKeys.SetEquals(old), $"the first table held {Py.Repr(Sorted(firstKeys))}, expected {Py.Repr(Sorted(old))}");

        var answered = (await ddb.DeleteTableAsync(table)).TableDescription.TableStatus?.Value;
        Ensure(answered == "DELETING", $"DeleteTable answered TableStatus={Py.Repr(answered)}");
        var (code, message) = await Gone(ctx, ddb, table);
        Ensure(code == "ResourceNotFoundException", $"DescribeTable of the deleted table answered code {Py.Repr(code)}");
        Ensure(
            message is not null && message.StartsWith("Requested resource not found", StringComparison.Ordinal) && message.EndsWith(" not found", StringComparison.Ordinal),
            $"DescribeTable of the deleted table answered message {Py.Repr(message)}");

        await ddb.CreateTableAsync(Shape(table));
        ctx.OnCleanup(() => Remove(ddb, table));
        var second = await Active(ctx, ddb, table);
        Ensure(Uuid().IsMatch(second.TableId), $"the new table's TableId is not a UUID: {Py.Repr(second.TableId)}");
        Ensure(second.TableId != firstId, "the table created again kept the deleted table's TableId");
        Ensure(second.ItemCount == 0, $"the new table reports ItemCount={Py.Repr(second.ItemCount)}");

        foreach (var pk in old)
        {
            var got = await Soon(() => ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", S(pk))), ConsistentRead = true }));
            Ensure(got.Item is null, $"item {Py.Repr(pk)} of the deleted table read back from the new one: {Py.Repr(got.Item)}");
        }

        var fresh = Item(("pk", S("delta")), ("gen", S("second")));
        await Soon(() => ddb.PutItemAsync(table, fresh));
        var keys = await Keys(ddb, table);
        Ensure(keys.SetEquals(["delta"]), $"a consistent Scan of the new table held {Py.Repr(Sorted(keys))}, expected ['delta']");
    }

    private static CreateTableRequest Shape(string table) => new()
    {
        TableName = table,
        AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
        KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    private static List<string> Sorted(IEnumerable<string> keys) => [.. keys.OrderBy(k => k, StringComparer.Ordinal)];

    /// <summary><c>_budget</c>: <paramref name="wantSeconds"/>, cut down to what the runner still allows, minus a margin for the failure report.</summary>
    private static double Budget(FidelityContext ctx, double wantSeconds) => Math.Max(1.0, Math.Min(wantSeconds, ctx.TimeLeftSeconds - 10.0));

    /// <summary>Deletes the table and waits until DescribeTable no longer finds it; other errors raise.</summary>
    private static async Task Remove(IAmazonDynamoDB ddb, string table)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                await ddb.DeleteTableAsync(table);
                break;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }
            catch (ResourceInUseException) when (attempt != 5)
            {
                // A table still CREATING or DELETING refuses the delete; back off and look again.
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2 * Math.Pow(2, attempt)));
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>Polls DescribeTable until the table is ACTIVE and returns its description; raises on expiry.</summary>
    private static async Task<TableDescription> Active(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var budget = Budget(ctx, 180.0);
        var clock = FidelityTime.StartNew();
        var seen = "UNSEEN";
        while (true)
        {
            try
            {
                var desc = (await ddb.DescribeTableAsync(table)).Table;
                seen = desc.TableStatus?.Value ?? "UNSEEN";
                if (seen == "ACTIVE")
                {
                    return desc;
                }
            }
            catch (ResourceNotFoundException)
            {
            }

            Ensure(clock.Elapsed.TotalSeconds < budget, $"table {table} last read {Py.Repr(seen)}, never ACTIVE");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Polls DescribeTable until it refuses the name; returns that refusal's (code, message).</summary>
    private static async Task<(string?, string?)> Gone(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var budget = Budget(ctx, 180.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(() => ddb.DescribeTableAsync(table));
            if (error is not null)
            {
                return (error.Code, error.Message);
            }

            Ensure(clock.Elapsed.TotalSeconds < budget, $"table {table} still read {Py.Repr(response!.Table.TableStatus?.Value)} after the delete");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>fn(), resent with backoff while a table that just turned ACTIVE still answers not found.</summary>
    private static async Task<T> Soon<T>(Func<Task<T>> fn)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await fn();
            }
            catch (ResourceNotFoundException) when (attempt != 7)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1.0 * Math.Pow(2, attempt), 8.0)));
        }
    }

    private static async Task<HashSet<string>> Keys(IAmazonDynamoDB ddb, string table)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            keys.UnionWith((page.Items ?? []).Select(i => i["pk"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        return keys;
    }
}
