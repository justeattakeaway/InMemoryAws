// Translated from behavioral/dynamodb/check_transact_write_items_spanning_a_creating_table_rejected_until_active.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-spanning-a-creating-table-rejected-until-active</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsSpanningACreatingTableRejectedUntilActive
{
    private const string Check = "transact-write-items-spanning-a-creating-table-rejected-until-active";
    private static readonly (string?, string?) NotReady = ("ResourceNotFoundException", "Requested resource not found");

    /// <summary>
    /// A TransactWriteItems naming a table CreateTable still reports CREATING is refused with
    /// ResourceNotFoundException and writes nothing, not even its put to an ACTIVE table; once the
    /// new table is ACTIVE the identical transaction commits both items.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-spanning-a-creating-table-rejected-until-active")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var ready = FidelityContext.UniqueName("sim2real-txready-");
        await ddb.CreateKeyedTable(ready, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, ready, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(ready, delaySeconds: 2, maxAttempts: 150);
        await AwaitWritable(ddb, ready, ctx);

        var fresh = FidelityContext.UniqueName("sim2real-txfresh-");
        var readyItem = Item(("pk", S("in-ready-table")), ("v", S("one")));
        var freshItem = Item(("pk", S("in-fresh-table")), ("v", S("two")));
        Task<TransactWriteItemsResponse> WriteBoth() => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = ready, Item = readyItem } },
                new TransactWriteItem { Put = new Put { TableName = fresh, Item = freshItem } },
            ],
        });

        var created = await ddb.CreateKeyedTable(fresh, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, fresh, waitMaxAttempts: 150));
        var status = created.TableDescription.TableStatus?.Value;
        Ensure(status == "CREATING", $"CreateTable answered status {Py.Repr(status)}, expected 'CREATING'");

        var got = await RefusedWith(
            WriteBoth,
            answer => $"expected the transaction to be refused, but it succeeded: {answer}");
        Ensure(got == NotReady, $"a transaction naming a CREATING table answered {Py.Repr(got)}, expected {Py.Repr(NotReady)}");

        var seen = await ddb.ConsistentItem(ready, Item(("pk", readyItem["pk"])));
        Ensure(seen is null, $"the refused transaction still wrote to the ACTIVE table: {Py.Repr(seen)}");

        await ddb.WaitForTableExists(fresh, delaySeconds: 2, maxAttempts: 150);
        await AwaitWritable(ddb, fresh, ctx);
        var early = await ddb.ConsistentItem(fresh, Item(("pk", freshItem["pk"])));
        Ensure(early is null, $"the refused transaction still wrote to the new table: {Py.Repr(early)}");
        await WriteBoth();
        var storedReady = await ddb.ConsistentItem(ready, Item(("pk", readyItem["pk"])));
        var storedFresh = await ddb.ConsistentItem(fresh, Item(("pk", freshItem["pk"])));
        Ensure(Py.Equal(storedReady, readyItem), $"the committed transaction stored {Py.Repr(storedReady)} in the ready table");
        Ensure(Py.Equal(storedFresh, freshItem), $"the committed transaction stored {Py.Repr(storedFresh)} in the new table");
    }

    /// <summary>Poll until a put on the ACTIVE table is served; a new table can refuse writes briefly.</summary>
    private static async Task AwaitWritable(IAmazonDynamoDB ddb, string table, FidelityContext ctx)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(5.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60)));
        var probe = Item(("pk", S("writable-probe")));
        while (true)
        {
            try
            {
                await ddb.PutItemAsync(table, probe);
                await ddb.DeleteItemAsync(table, probe);
                return;
            }
            catch (ResourceNotFoundException)
            {
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table {table} stayed unwritable after it reported ACTIVE");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
