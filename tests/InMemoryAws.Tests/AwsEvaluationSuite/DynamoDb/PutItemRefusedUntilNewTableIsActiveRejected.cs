// Translated from behavioral/dynamodb/check_put_item_refused_until_new_table_is_active_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-refused-until-new-table-is-active-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemRefusedUntilNewTableIsActiveRejected
{
    private const string Check = "put-item-refused-until-new-table-is-active-rejected";
    private static readonly (string?, string?) NotActive = ("ResourceNotFoundException", "Requested resource not found");

    /// <summary>Writes attempted while the new table may still be CREATING; each is one PutItem.</summary>
    private const int EarlyAttempts = 20;

    /// <summary>Bounds the wait for an on-demand table with no indexes to report ACTIVE.</summary>
    private const double ActiveDeadlineSeconds = 240.0;

    /// <summary>
    /// A write to a newly created table may be refused only as ResourceNotFoundException, and a
    /// refused write stores nothing; once DescribeTable reports ACTIVE a write is accepted and
    /// readable, and the table holds exactly the accepted writes.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_CreateTable.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/WorkingWithTables.Basics.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-refused-until-new-table-is-active-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-early-");
        var created = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => Gone(ddb, table));
        var firstStatus = created.TableDescription.TableStatus?.Value;
        Ensure(firstStatus is "CREATING" or "ACTIVE", $"CreateTable answered TableStatus {Py.Repr(firstStatus)}, expected CREATING or ACTIVE");

        var refused = new List<string>();
        var accepted = new List<string>();
        for (var i = 0; i < EarlyAttempts; i++)
        {
            var key = $"early-{i:00}";
            var error = await FidelityContext.CaptureError(() => ddb.PutItemAsync(table, Item(("id", S(key)), ("n", N(i.ToString(System.Globalization.CultureInfo.InvariantCulture))))));
            if (error is not null)
            {
                var got = (error.Code, error.Message);
                Ensure(got == NotActive, $"PutItem {Py.Repr(key)} to the new table was refused with {Py.Repr(got)}, expected {Py.Repr(NotActive)}");
                refused.Add(key);
                await FidelityTime.Delay(TimeSpan.FromSeconds(1)); // the new table does not take writes yet; try the next key
                continue;
            }

            accepted.Add(key);
            break;
        }

        var budget = Math.Max(1.0, Math.Min(ActiveDeadlineSeconds, ctx.TimeLeftSeconds - 5.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            if (status == "ACTIVE")
            {
                break;
            }

            Ensure(clock.Elapsed.TotalSeconds < budget, $"the table stayed {Py.Repr(status)} and never became ACTIVE");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        await ddb.PutItemAsync(table, Item(("id", S("after-active")), ("n", N("-1"))));
        accepted.Add("after-active");
        var read = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("id", S("after-active"))), ConsistentRead = true });
        Ensure(
            read.Item is { } item && item.TryGetValue("n", out var n) && n.N == "-1",
            $"the write made once the table was ACTIVE read back as {Py.Repr(read.Item)}");

        var stored = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            stored.UnionWith((page.Items ?? []).Select(i => i["id"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } last ? last : null;
        }
        while (start is not null);

        static List<string> Sorted(IEnumerable<string> keys) => [.. keys.OrderBy(k => k, StringComparer.Ordinal)];
        Ensure(
            stored.SetEquals(accepted),
            $"the table holds {Py.Repr(Sorted(stored))}; only the accepted writes {Py.Repr(Sorted(accepted))} " +
            $"may be stored, none of the refused ones {Py.Repr(Sorted(refused))}");
        foreach (var key in refused)
        {
            var miss = await ddb.GetItemAsync(new GetItemRequest { TableName = table, Key = Item(("id", S(key))), ConsistentRead = true });
            Ensure(miss.Item is null, $"refused write {Py.Repr(key)} is readable: {Py.Repr(miss.Item)}");
        }
    }

    /// <summary>Deletes the table once it can be deleted and waits until DescribeTable no longer finds it.</summary>
    private static async Task Gone(IAmazonDynamoDB ddb, string table)
    {
        var clock = FidelityTime.StartNew();
        while (true)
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
            catch (ResourceInUseException) when (clock.Elapsed.TotalSeconds <= 240.0)
            {
                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 120);
    }
}
