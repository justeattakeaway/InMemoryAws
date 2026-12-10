// Translated from behavioral/dynamodb/check_deleted_table_refuses_item_calls_and_its_name_returns_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.deleted-table-refuses-item-calls-and-its-name-returns-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedTableRefusesItemCallsAndItsNameReturnsEmpty
{
    private const string Check = "deleted-table-refuses-item-calls-and-its-name-returns-empty";
    private const double GoneBudgetSeconds = 240;

    /// <summary>
    /// Once DeleteTable completes, item reads and writes on the name are refused as not found, and
    /// a table created again under that name starts empty: no item outlives the deleted table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.deleted-table-refuses-item-calls-and-its-name-returns-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the deleted table to go until time_left() - 60 s, which under the runner's 60-second emulator budget is already past, so it gives up while the table is still DELETING (DynamoDbTransitionDelay, 2 s)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddbgone-");
        var key = Item(("id", S("survivor")));
        Dictionary<string, AttributeValue> With(string note) => Item(("id", S("survivor")), ("note", S(note)));

        var first = await Create(ddb, table);
        ctx.OnCleanup(() => Drop(ddb, table));
        Ensure(
            first.TableStatus == TableStatus.CREATING || first.TableStatus == TableStatus.ACTIVE,
            $"CreateTable answered status {Py.Repr(first.TableStatus?.Value)}");
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        await ddb.PutItemAsync(table, With("written before delete"));
        var before = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = key, ConsistentRead = true });
        Ensure(
            before.Item is { } b && b.TryGetValue("note", out var note) && note.S == "written before delete",
            $"the control read before delete returned {Py.Repr(before.Item)}");

        var deleted = (await ddb.DeleteTableAsync(table)).TableDescription;
        Ensure(
            deleted.TableStatus == TableStatus.ACTIVE || deleted.TableStatus == TableStatus.DELETING,
            $"DeleteTable answered status {Py.Repr(deleted.TableStatus?.Value)}");
        await WaitGone(ddb, table, ctx);

        var missing = ("ResourceNotFoundException", "Requested resource not found");
        var got = await Refused(() => ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = key, ConsistentRead = true }));
        Ensure(got == missing, $"GetItem on the deleted table gave {Py.Repr(got)}");
        got = await Refused(() => ddb.PutItemAsync(table, With("late")));
        Ensure(got == missing, $"PutItem on the deleted table gave {Py.Repr(got)}");
        var (code, message) = await Refused(() => ddb.DeleteTableAsync(table));
        Ensure(code == "ResourceNotFoundException", $"a second DeleteTable on the deleted table gave code {Py.Repr(code)}");
        Ensure(
            message is not null && message.StartsWith("Requested resource not found", StringComparison.Ordinal) && message.Contains(table, StringComparison.Ordinal),
            $"a second DeleteTable answered {Py.Repr(message)}, expected a not-found message naming the table");

        await Create(ddb, table);
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        // The re-created name may take a moment to route item calls to the new table.
        var again = await ServedRead(ddb, table, key);
        Ensure(again.Item is null, $"the re-created table holds the old item {Py.Repr(again.Item)}");
        var count = (await ddb.ScanAsync(new ScanRequest { TableName = table, Select = Select.COUNT, ConsistentRead = true })).Count;
        Ensure(count == 0, $"the re-created table scans {count} items, expected none");
        await ddb.PutItemAsync(table, With("written after re-create"));
        var after = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = key, ConsistentRead = true });
        Ensure(
            after.Item is { } a && a.TryGetValue("note", out var late) && late.S == "written after re-create",
            $"the re-created table read back {Py.Repr(after.Item)}");
    }

    /// <summary>Delete the table once it can be deleted; an absent table is already gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            if (status == "CREATING")
            {
                await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 25);
            }

            if (status != "DELETING")
            {
                await ddb.DeleteTableAsync(name);
            }
        }
        catch (ResourceNotFoundException)
        {
        }
    }

    /// <summary>(code, message) of the error the call raises; a success raises, quoting the answer.</summary>
    private static async Task<(string?, string?)> Refused<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"the call was accepted: {Py.Repr(answer)}");
        }

        return (error.Code, error.Message);
    }

    private static async Task<TableDescription> Create(IAmazonDynamoDB ddb, string name) =>
        (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;

    /// <summary>Poll DescribeTable until the table is not found, within what the check has left.</summary>
    private static async Task WaitGone(IAmazonDynamoDB ddb, string name, FidelityContext ctx)
    {
        var left = ctx.TimeLeftSeconds;
        var budget = Math.Min(GoneBudgetSeconds, left != 0 ? left - 60 : GoneBudgetSeconds);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            string? status;
            try
            {
                status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"the deleted table still describes as {Py.Repr(status)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>GetItem on a table just made ACTIVE, polled while its name still answers not found.</summary>
    private static async Task<GetItemResponse> ServedRead(IAmazonDynamoDB ddb, string name, Dictionary<string, AttributeValue> key)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            try
            {
                return await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true });
            }
            catch (ResourceNotFoundException ex)
            {
                if (clock.Elapsed.TotalSeconds > 120)
                {
                    throw new FidelityAssertionException("the re-created ACTIVE table still refused GetItem", ex);
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
