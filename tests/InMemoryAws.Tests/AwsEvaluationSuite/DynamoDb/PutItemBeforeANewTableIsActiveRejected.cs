// Translated from behavioral/dynamodb/check_put_item_before_a_new_table_is_active_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-before-a-new-table-is-active-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemBeforeANewTableIsActiveRejected
{
    private const string Check = "put-item-before-a-new-table-is-active-rejected";
    private static readonly (string?, string?) NotFound = ("ResourceNotFoundException", "Requested resource not found");

    // What Put answers for an accepted write: no AWS error code is bracketed.
    private static readonly (string?, string?) Accepted = ("<accepted>", "");

    /// <summary>
    /// A write the new table answers while it still reads CREATING is refused as not found and
    /// stores nothing; once the table is ACTIVE the identical write succeeds and a consistent read
    /// returns it.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-before-a-new-table-is-active-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-early-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("ticket", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("ticket", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        var first = created.TableDescription.TableStatus?.Value;
        Ensure(first is "CREATING" or "ACTIVE", $"CreateTable answered TableStatus={Py.Repr(first)}");

        // Write at once and keep writing (bounded) until one write lands. Each write is followed by
        // a DescribeTable: the status only moves CREATING -> ACTIVE, so a table that still reads
        // CREATING after a write was not ACTIVE when that write arrived, and the write must be refused.
        var refused = new Dictionary<string, (string?, string?)>(StringComparer.Ordinal);
        var refusedWhileCreating = new List<string>();
        string? landed = null;
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var label = $"early-{attempt:00}";
            var outcome = await Put(ddb, table, label);
            var after = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            if (after == "CREATING")
            {
                Ensure(outcome != Accepted, $"write {Py.Repr(label)} was accepted although the table still reads CREATING after it");
                refusedWhileCreating.Add(label);
            }

            if (outcome == Accepted)
            {
                Ensure(after == "ACTIVE", $"write {Py.Repr(label)} was accepted with the table reading {Py.Repr(after)}");
                landed = label;
                break;
            }

            refused[label] = outcome;
            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * (attempt + 1))));
        }

        Ensure(landed is not null, $"no write landed in 30 attempts; refusals {RefusalsRepr(refused)}");
        var wrong = refused.Where(kv => kv.Value != NotFound).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        Ensure(wrong.Count == 0, $"writes before the table was usable were refused as {RefusalsRepr(wrong)}, expected {Py.Repr(NotFound)}");

        await AwaitActive(ddb, table);
        var stored = (await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true })).Items ?? [];
        var labels = stored.Select(i => i["ticket"].S).OrderBy(l => l, StringComparer.Ordinal).ToList();
        Ensure(labels.SequenceEqual([landed]), $"the table holds {Py.Repr(labels)}; only {Py.Repr(landed)} was accepted");
        foreach (var label in refused.Keys)
        {
            var gone = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("ticket", S(label))), ConsistentRead = true });
            Ensure(gone.Item is null, $"refused write {Py.Repr(label)} was stored as {Py.Repr(gone.Item)}");
        }

        var replay = "early-00";
        var again = await Put(ddb, table, replay);
        Ensure(again == Accepted, $"the same write to the ACTIVE table was refused with {Py.Repr(again)}");
        var read = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("ticket", S(replay))), ConsistentRead = true });
        Ensure(
            Py.Equal(read.Item, Item(("ticket", S(replay)), ("lane", S("intake")))),
            $"the write to the ACTIVE table read back as {Py.Repr(read.Item)}");
    }

    private static string RefusalsRepr(Dictionary<string, (string?, string?)> refusals) =>
        "{" + string.Join(", ", refusals.Select(kv => $"{Py.Repr(kv.Key)}: {Py.Repr(kv.Value)}")) + "}";

    /// <summary>Poll DescribeTable until the table reports ACTIVE; raises with the last status otherwise.</summary>
    private static async Task AwaitActive(IAmazonDynamoDB ddb, string table, double budgetSeconds = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            if (status == "ACTIVE")
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds >= budgetSeconds)
            {
                throw Fail($"table still {Py.Repr(status)} after {budgetSeconds} s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }

    /// <summary>Delete the table once it is ACTIVE (a CREATING table refuses the delete), then wait it out.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string table)
    {
        try
        {
            await AwaitActive(ddb, table);
            await ddb.DeleteTableAsync(table);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 60);
    }

    /// <summary>PutItem of the item named <paramref name="label"/>: Accepted on success, else the (code, message) refusal.</summary>
    private static async Task<(string?, string?)> Put(IAmazonDynamoDB ddb, string table, string label)
    {
        var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, Item(("ticket", S(label)), ("lane", S("intake")))));
        return error is null ? Accepted : (error.Code, error.Message);
    }
}
