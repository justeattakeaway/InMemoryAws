// Translated from behavioral/dynamodb/check_transact_condition_check_on_a_just_deleted_item_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-condition-check-on-a-just-deleted-item-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactConditionCheckOnAJustDeletedItemRejected
{
    private const string Check = "transact-condition-check-on-a-just-deleted-item-rejected";

    /// <summary>
    /// Right after DeleteItem, a consistent GetItem finds nothing and a transaction whose ConditionCheck
    /// needs that item is cancelled, leaving its sibling Put unapplied; with the item put back it commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-condition-check-on-a-just-deleted-item-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-tcdl-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(Remover(ddb, table));
        await WaitActive(ctx, ddb, table);

        var accountKey = Item(("pk", S("account#7")));
        var ledgerKey = Item(("pk", S("ledger#7")));
        await Soon(() => ddb.PutItemAsync(table, Item(("pk", S("account#7")), ("open", Bool(true)))));
        var held = await ddb.ConsistentItem(table, accountKey);
        Ensure(Py.Equal(held?.GetValueOrDefault("open"), Bool(true)), $"the put item read back as {Py.Repr(held)}");
        await ddb.DeleteItemAsync(table, accountKey);
        var after = await ddb.ConsistentItem(table, accountKey);
        Ensure(after is null, $"a consistent GetItem after DeleteItem still returned {Py.Repr(after)}");

        List<TransactWriteItem> items =
        [
            new() { Put = new Put { TableName = table, Item = Item(("pk", S("ledger#7")), ("entry", S("credit"))) } },
            new() { ConditionCheck = new ConditionCheck { TableName = table, Key = accountKey, ConditionExpression = "attribute_exists(pk)" } },
        ];
        var error = await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = items }),
            result => $"the transaction was expected to be cancelled, but it committed: {result}");
        var (code, message) = error.CodeAndMessage();
        var reasons = (error.CancellationReasons() ?? []).Select(r => ((string?)r.Code, (string?)r.Message)).ToList();
        Ensure(
            (code, message) == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons [None, ConditionalCheckFailed]"),
            $"the transaction was refused with {Py.Repr((code, message))}");
        Ensure(
            reasons.SequenceEqual(new (string?, string?)[] { ("None", null), ("ConditionalCheckFailed", "The conditional request failed") }),
            $"the cancellation reasons were {Py.Repr(reasons)}");
        var stray = await ddb.ConsistentItem(table, ledgerKey);
        Ensure(stray is null, $"the Put of the cancelled transaction was applied: {Py.Repr(stray)}");

        await ddb.PutItemAsync(table, Item(("pk", S("account#7")), ("open", Bool(true))));
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = items });
        var ledger = await ddb.ConsistentItem(table, ledgerKey);
        Ensure(
            Py.Equal(ledger?.GetValueOrDefault("entry"), S("credit")),
            $"with the item put back the identical transaction left the ledger at {Py.Repr(ledger)}");
    }

    /// <summary><paramref name="wantSeconds"/>, cut down to what the runner still allows, minus a margin for the failure report.</summary>
    private static double Budget(FidelityContext ctx, double wantSeconds) => Math.Max(1.0, Math.Min(wantSeconds, ctx.TimeLeftSeconds - 10.0));

    /// <summary>Deletes <paramref name="table"/> and waits until DescribeTable no longer finds it; other errors raise.</summary>
    private static Func<Task> Remover(IAmazonDynamoDB ddb, string table) => async () =>
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var error = await FidelityContext.CaptureError(() => ddb.DeleteTableAsync(table));
            if (error is null)
            {
                break;
            }

            if (error.Code == "ResourceNotFoundException")
            {
                return;
            }

            // A table still CREATING refuses the delete; back off and send it again.
            if (error.Code != "ResourceInUseException" || attempt == 5)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2 * Math.Pow(2, attempt)));
        }

        await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
    };

    private static async Task WaitActive(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Budget(ctx, 180.0));
        var seen = "UNSEEN";
        while (true)
        {
            try
            {
                seen = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value ?? seen;
            }
            catch (ResourceNotFoundException)
            {
            }

            if (seen == "ACTIVE")
            {
                return;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table {table} last read {Py.Repr(seen)}, never ACTIVE");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary><paramref name="fn"/>(), resent with backoff while a table that just turned ACTIVE still answers not found.</summary>
    private static async Task<T> Soon<T>(Func<Task<T>> fn)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await fn();
            }
            catch (ResourceNotFoundException) when (attempt < 7)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 8.0)));
        }
    }
}
