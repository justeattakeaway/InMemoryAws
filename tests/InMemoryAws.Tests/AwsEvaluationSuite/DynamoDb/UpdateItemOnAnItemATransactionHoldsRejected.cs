// Translated from behavioral/dynamodb/check_update_item_on_an_item_a_transaction_holds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-on-an-item-a-transaction-holds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemOnAnItemATransactionHoldsRejected
{
    private const string Check = "update-item-on-an-item-a-transaction-holds-rejected";
    private const string Conflict = "TransactionConflictException";
    private const string ConflictText = "Transaction is ongoing for the item";
    private const string Cancelled = "TransactionCanceledException";

    // Each transaction also writes this many items of its own, which widens the window it holds the ledger.
    private const int Companions = 9;
    private const int TransactionsPerRound = 6;
    private const int WritersPerRound = 4;
    private const int CallsPerWriter = 2;

    // The race stops at the first refused UpdateItem, or after this many rounds.
    private const int Rounds = 3;

    /// <summary>
    /// UpdateItem on an item an in-flight TransactWriteItems holds is refused with
    /// TransactionConflictException and its exact message, adds nothing, and succeeds once uncontended.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbTransactionConflicts, "transactions never overlap an update, so no UpdateItem is ever refused TransactionConflictException and the race is never observed")]
    [DisplayName("dynamodb.update-item-on-an-item-a-transaction-holds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // No SDK retry, so every refusal AWS sends reaches the check.
        var once = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-holdconflict-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);
        await ddb.PutItemAsync(table, Spread(LedgerKey(), ("total", N("0"))));

        // Positive control: an uncontended UpdateItem is accepted and lands.
        await AddOne(once, table);
        var total = await LedgerTotal(ddb, table);
        Ensure(total == 1, $"an uncontended UpdateItem adds 1 to the ledger, total is {total}");

        var writerRefusals = new List<(string?, string?)>();
        var txnRefusals = new List<string?>();
        var updatesAccepted = 0;
        var txnsCommitted = 0;
        var countsLock = new Lock();

        for (var rnd = 0; rnd < Rounds; rnd++)
        {
            var round = rnd;
            var start = new AsyncBarrier(TransactionsPerRound + WritersPerRound);

            async Task Transact(int i)
            {
                await start.SignalAndWait();
                var error = await FidelityContext.CaptureError(() => once.TransactWriteItemsAsync(Transaction(table, $"r{round}t{i}")));
                lock (countsLock)
                {
                    if (error is null)
                    {
                        txnsCommitted++;
                    }
                    else
                    {
                        txnRefusals.Add(error.Code);
                    }
                }
            }

            async Task Write()
            {
                await start.SignalAndWait();
                for (var call = 0; call < CallsPerWriter; call++)
                {
                    var error = await FidelityContext.CaptureError(() => AddOne(once, table));
                    lock (countsLock)
                    {
                        if (error is null)
                        {
                            updatesAccepted++;
                        }
                        else
                        {
                            writerRefusals.Add(error.CodeAndMessage());
                        }
                    }
                }
            }

            using (ctx.Concurrently())
            {
                var jobs = Enumerable.Range(0, TransactionsPerRound).Select(i => FidelityTime.Run(() => Transact(i)))
                    .Concat(Enumerable.Range(0, WritersPerRound).Select(_ => FidelityTime.Run(Write)))
                    .ToList();
                await Task.WhenAll(jobs);
            }

            if (writerRefusals.Count > 0)
            {
                break;
            }
        }

        Ensure(
            writerRefusals.Count > 0,
            $"no UpdateItem was refused while {Rounds * TransactionsPerRound} transactions wrote " +
            $"the same item; expected at least one {Py.Repr(Conflict)}");
        var odd = writerRefusals.Where(r => r != (Conflict, ConflictText)).Distinct().ToList();
        Ensure(
            odd.Count == 0,
            "an UpdateItem that meets an ongoing transaction is refused as " +
            $"{Py.Repr((Conflict, ConflictText))} only; got {Py.Repr(odd)}");
        var oddTxn = txnRefusals.Where(c => c != Cancelled).Distinct().ToList();
        Ensure(oddTxn.Count == 0, $"a transaction that loses on the ledger is cancelled as {Py.Repr(Cancelled)}; got {Py.Repr(oddTxn)}");

        total = await LedgerTotal(ddb, table);
        var expected = 1 + updatesAccepted + txnsCommitted;
        Ensure(
            total == expected,
            "the ledger holds the control, every accepted UpdateItem and every committed transaction " +
            $"({expected}); got {total} with {writerRefusals.Count} refused UpdateItems");

        // Restore: with nothing contending, the identical UpdateItem is accepted again.
        await AddOne(once, table);
        var after = await LedgerTotal(ddb, table);
        Ensure(after == expected + 1, $"the uncontended UpdateItem adds 1: expected {expected + 1}, got {after}");
    }

    private static Dictionary<string, AttributeValue> LedgerKey() => Item(("pk", S("ledger")));

    private static async Task<int> LedgerTotal(IAmazonDynamoDB ddb, string table) =>
        int.Parse((await ddb.ConsistentItem(table, LedgerKey()))!["total"].N, CultureInfo.InvariantCulture);

    private static Task<UpdateItemResponse> AddOne(IAmazonDynamoDB ddb, string table) => ddb.UpdateItemAsync(new UpdateItemRequest
    {
        TableName = table,
        Key = LedgerKey(),
        UpdateExpression = "ADD #t :inc",
        ExpressionAttributeNames = Names(("#t", "total")),
        ExpressionAttributeValues = Item((":inc", N("1"))),
    });

    /// <summary>The same ADD on the ledger, with <see cref="Companions"/> puts of the transaction's own.</summary>
    private static TransactWriteItemsRequest Transaction(string table, string label) => new()
    {
        TransactItems =
        [
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = table,
                    Key = LedgerKey(),
                    UpdateExpression = "ADD #t :inc",
                    ExpressionAttributeNames = Names(("#t", "total")),
                    ExpressionAttributeValues = Item((":inc", N("1"))),
                },
            },
            .. Enumerable.Range(0, Companions).Select(n => new TransactWriteItem
            {
                Put = new Put { TableName = table, Item = Item(("pk", S($"entry#{label}#{n}"))) },
            }),
        ],
    };

    /// <summary><c>threading.Barrier</c>, waited on with <c>timeout=30</c>: every participant waits until all have arrived.</summary>
    private sealed class AsyncBarrier(int participants)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        public async Task SignalAndWait()
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _all.TrySetResult();
            }

            Ensure(await FidelityTime.WaitAsync(_all.Task, TimeSpan.FromSeconds(30)), "BrokenBarrierError");
        }
    }
}
