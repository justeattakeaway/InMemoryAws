// Translated from behavioral/dynamodb/check_transact_write_items_hundred_mixed_actions_across_two_tables_all_apply.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-hundred-mixed-actions-across-two-tables-all-apply</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsHundredMixedActionsAcrossTwoTablesAllApply
{
    private const string Check = "transact-write-items-hundred-mixed-actions-across-two-tables-all-apply";
    private const int PerKind = 25;
    private const int OpeningBalance = 40;

    /// <summary>
    /// One transaction of exactly 100 actions, 25 each of Put, Update, Delete and ConditionCheck over two
    /// tables, applies every write: credits land, deletes remove, Puts appear, checked items stay as they were.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-hundred-mixed-actions-across-two-tables-all-apply")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var ledger = await MakeTable(ctx, ddb, "sim2real-behav-ledger-");
        var journal = await MakeTable(ctx, ddb, "sim2real-behav-journal-");
        foreach (var name in new[] { ledger, journal })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        }

        var credited = Enumerable.Range(0, PerKind).Select(n => $"credit-{n:00}").ToList();
        var closed = Enumerable.Range(0, PerKind).Select(n => $"close-{n:00}").ToList();
        var audited = Enumerable.Range(0, PerKind).Select(n => $"audit-{n:00}").ToList();
        var seed = credited.Select(k => Item(("pk", S(k)), ("balance", N($"{OpeningBalance}"))))
            .Concat(closed.Select(k => Item(("pk", S(k)), ("balance", N("0")))))
            .Concat(audited.Select(k => Item(("pk", S(k)), ("state", S("frozen")))))
            .ToList();
        await Seed(ddb, ledger, seed);

        var actions = new List<TransactWriteItem>();
        for (var n = 0; n < PerKind; n++)
        {
            actions.Add(new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = ledger,
                    Key = Item(("pk", S(credited[n]))),
                    UpdateExpression = "SET balance = balance + :amount",
                    ConditionExpression = "attribute_exists(pk)",
                    ExpressionAttributeValues = Item((":amount", N($"{n + 1}"))),
                },
            });
            actions.Add(new TransactWriteItem
            {
                Delete = new Delete
                {
                    TableName = ledger,
                    Key = Item(("pk", S(closed[n]))),
                    ConditionExpression = "balance = :zero",
                    ExpressionAttributeValues = Item((":zero", N("0"))),
                },
            });
            actions.Add(new TransactWriteItem
            {
                ConditionCheck = new ConditionCheck
                {
                    TableName = ledger,
                    Key = Item(("pk", S(audited[n]))),
                    ConditionExpression = "#st = :frozen",
                    ExpressionAttributeNames = Names(("#st", "state")),
                    ExpressionAttributeValues = Item((":frozen", S("frozen"))),
                },
            });
            actions.Add(new TransactWriteItem
            {
                Put = new Put
                {
                    TableName = journal,
                    Item = Item(("pk", S($"entry-{n:00}")), ("closes", S(closed[n]))),
                    ConditionExpression = "attribute_not_exists(pk)",
                },
            });
        }

        Ensure(actions.Count == 100, $"the transaction must carry exactly 100 actions, built {actions.Count}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = actions });

        var ledgerItems = await StoredByKey(ddb, ledger);
        Ensure(
            Sorted(ledgerItems.Keys).SequenceEqual(Sorted(credited.Concat(audited))),
            $"after the commit the ledger must hold the 25 credited and 25 audited items and none of the " +
            $"25 deleted ones; it holds {ledgerItems.Count}: " +
            $"{Py.Repr(Sorted(ledgerItems.Keys.Except(credited).Except(audited)).Take(5).ToList())} unexpected");
        var balances = credited.ToDictionary(k => k, k => ledgerItems[k]["balance"].N, StringComparer.Ordinal);
        var wantBalances = credited.Select((k, n) => (k, n)).ToDictionary(t => t.k, t => $"{OpeningBalance + t.n + 1}", StringComparer.Ordinal);
        Ensure(Py.Equal(balances, wantBalances), $"credited balances {Py.Repr(balances)}, expected {Py.Repr(wantBalances)}");
        var changed = audited.Where(k => !Py.Equal(ledgerItems[k], Item(("pk", S(k)), ("state", S("frozen"))))).ToList();
        Ensure(changed.Count == 0, $"ConditionCheck targets must be left as seeded, changed: {Py.Repr(changed)}");

        var journalItems = await StoredByKey(ddb, journal);
        var wantJournal = Enumerable.Range(0, PerKind).ToDictionary(n => $"entry-{n:00}", n => (string?)closed[n], StringComparer.Ordinal);
        var gotJournal = journalItems.ToDictionary(kv => kv.Key, kv => kv.Value.GetValueOrDefault("closes")?.S, StringComparer.Ordinal);
        Ensure(Py.Equal(gotJournal, wantJournal), $"the second table holds {Py.Repr(gotJournal)}, expected {Py.Repr(wantJournal)}");
    }

    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        return name;
    }

    /// <summary>The check's <c>_seed</c>: BatchWriteItem chunks of 25, resending unprocessed ones up to 6 times.</summary>
    private static async Task Seed(IAmazonDynamoDB ddb, string table, List<Dictionary<string, AttributeValue>> items)
    {
        for (var start = 0; start < items.Count; start += 25)
        {
            Dictionary<string, List<WriteRequest>>? pending = new(StringComparer.Ordinal) { [table] = SeededTable.Puts(items.Skip(start).Take(25)) };
            for (var attempt = 0; attempt < 6; attempt++)
            {
                pending = (await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = pending })).UnprocessedItems;
                if (pending is not { Count: > 0 })
                {
                    break;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0, 0.25 * Math.Pow(2, attempt))));
            }

            Ensure(pending is not { Count: > 0 }, $"seeding left unprocessed writes after 6 attempts: {Py.Repr(pending)}");
        }
    }
}
