// Translated from behavioral/dynamodb/check_put_item_sent_while_table_creating_is_stored_only_if_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-sent-while-table-creating-is-stored-only-if-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemSentWhileTableCreatingIsStoredOnlyIfAccepted
{
    private const string Check = "put-item-sent-while-table-creating-is-stored-only-if-accepted";

    /// <summary>
    /// A PutItem sent right after CreateTable is either refused as not found and never stored, or
    /// accepted and readable; once DescribeTable reads ACTIVE a write is accepted and readable.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-sent-while-table-creating-is-stored-only-if-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ctpw-");

        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Remove(ddb, table));
        var first = created.TableDescription.TableStatus?.Value;
        Ensure(first is "CREATING" or "ACTIVE", $"CreateTable answered TableStatus={Py.Repr(first)}");

        var early = Item(("pk", S("sent-before-active")), ("note", S("early")));
        var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, early));
        (string?, string?)? refusal = error is null ? null : (error.Code, error.Message);

        var status = await StatusUntilActive(ctx, ddb, table);
        Ensure(status == "ACTIVE", $"the table read {Py.Repr(status)} when the wait for ACTIVE ran out");

        var late = Item(("pk", S("sent-after-active")), ("note", S("late")));
        await PutOnceWritable(ddb, table, late);
        var gotLate = await Read(ddb, table, "sent-after-active");
        Ensure(Py.Equal(gotLate, late), $"the item written once ACTIVE read back as {Py.Repr(gotLate)}, expected {Py.Repr(late)}");

        var gotEarly = await Read(ddb, table, "sent-before-active");
        HashSet<string> expectedKeys;
        if (refusal is null)
        {
            Ensure(Py.Equal(gotEarly, early), $"the accepted early write read back as {Py.Repr(gotEarly)}, expected {Py.Repr(early)}");
            expectedKeys = ["sent-before-active", "sent-after-active"];
        }
        else
        {
            Ensure(
                refusal == ("ResourceNotFoundException", "Requested resource not found"),
                $"the PutItem sent while the table was being created was refused with {Py.Repr(refusal)}");
            Ensure(gotEarly is null, $"the refused early write was stored anyway: {Py.Repr(gotEarly)}");
            expectedKeys = ["sent-after-active"];
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            keys.UnionWith((page.Items ?? []).Select(i => i["pk"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        static List<string> Sorted(IEnumerable<string> k) => [.. k.OrderBy(x => x, StringComparer.Ordinal)];
        Ensure(keys.SetEquals(expectedKeys), $"a consistent Scan held keys {Py.Repr(Sorted(keys))}, expected {Py.Repr(Sorted(expectedKeys))}");
    }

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
                // A table still CREATING refuses the delete; back off and send it again.
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2 * Math.Pow(2, attempt)));
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>Polls DescribeTable until the table reads ACTIVE or the budget runs out; returns the last status.</summary>
    private static async Task<string?> StatusUntilActive(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var budget = Budget(ctx, 180.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            string? status;
            try
            {
                status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException)
            {
                // A table created a moment ago can still read as not found.
                status = "UNSEEN";
            }

            if (status == "ACTIVE" || clock.Elapsed.TotalSeconds >= budget)
            {
                return status;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>PutItem, resent with backoff while the freshly ACTIVE table still answers not found.</summary>
    private static async Task PutOnceWritable(IAmazonDynamoDB ddb, string table, Dictionary<string, AttributeValue> item)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, item));
            if (error is null)
            {
                return;
            }

            var pending = (error.Code, error.Message) == ("ResourceNotFoundException", "Requested resource not found");
            if (!pending || attempt == 7)
            {
                throw new FidelityAssertionException(
                    $"PutItem on the ACTIVE table was refused {attempt + 1} time(s), last with {Py.Repr((error.Code, error.Message))}",
                    error.Exception);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(1.0 * Math.Pow(2, attempt), 8.0)));
        }
    }

    private static async Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string pk) =>
        (await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("pk", S(pk))), ConsistentRead = true })).Item;
}
