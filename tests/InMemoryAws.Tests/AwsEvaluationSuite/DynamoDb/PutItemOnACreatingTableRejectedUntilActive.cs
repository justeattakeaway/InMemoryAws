// Translated from behavioral/dynamodb/check_put_item_on_a_creating_table_rejected_until_active.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-on-a-creating-table-rejected-until-active</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemOnACreatingTableRejectedUntilActive
{
    private const string Check = "put-item-on-a-creating-table-rejected-until-active";
    private static readonly (string?, string?)? NotReady = ("ResourceNotFoundException", "Requested resource not found");

    /// <summary>
    /// CreateTable answers CREATING, and a PutItem sent straight after it is refused as not found
    /// and stores nothing; once the ACTIVE table serves a control item, the same PutItem succeeds.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-on-a-creating-table-rejected-until-active")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-creating-");
        var early = Item(("pk", S("written-early")), ("v", S("one")));

        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        var started = created.TableDescription.TableStatus?.Value;
        Ensure(started == "CREATING", $"CreateTable answered status {Py.Repr(started)}, expected 'CREATING'");

        var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, early));
        (string?, string?)? refused = error is null ? null : (error.Code, error.Message);
        Ensure(
            refused == NotReady,
            $"a PutItem on the table CreateTable reported CREATING answered {Py.Repr(refused)} " +
            $"(None means accepted), expected the refusal {Py.Repr(NotReady)}");

        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        await AwaitServed(ddb, table, Item(("pk", S("served-control")), ("v", S("control"))));
        var seen = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", early["pk"])), ConsistentRead = true });
        Ensure(seen.Item is null, $"the refused early write left an item behind: {Py.Repr(seen.Item)}");

        await ddb.PutItemAsync(table, early);
        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", early["pk"])), ConsistentRead = true })).Item;
        Ensure(Py.Equal(stored, early), $"the same PutItem on the ACTIVE table stored {Py.Repr(stored)}, expected {Py.Repr(early)}");
    }

    /// <summary>Wait out CREATING (DeleteTable refuses it), delete, and wait until the table is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    /// <summary>Write a control item and read it back, retrying only not found, until the item path serves the table.</summary>
    private static async Task AwaitServed(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> control, int attempts = 10)
    {
        var delay = 1.0;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            Dictionary<string, AttributeValue>? got;
            try
            {
                await ddb.PutItemAsync(table, control);
                got = (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", control["pk"])), ConsistentRead = true })).Item;
            }
            catch (ResourceNotFoundException) when (attempt != attempts - 1)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
                delay = Math.Min(delay * 2, 2.0);
                continue;
            }

            Ensure(Py.Equal(got, control), $"the control item on the ACTIVE table reads back as {Py.Repr(got)}, expected {Py.Repr(control)}");
            return;
        }
    }
}
