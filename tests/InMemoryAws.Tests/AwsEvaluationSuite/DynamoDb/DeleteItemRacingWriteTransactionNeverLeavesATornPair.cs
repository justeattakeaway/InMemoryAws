// Translated from behavioral/dynamodb/check_delete_item_racing_write_transaction_never_leaves_a_torn_pair.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-racing-write-transaction-never-leaves-a-torn-pair</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemRacingWriteTransactionNeverLeavesATornPair
{
    private const string Check = "delete-item-racing-write-transaction-never-leaves-a-torn-pair";
    private const int Rounds = 3;
    private const int Pairs = 50; // one transaction over 100 items, the most TransactWriteItems takes
    private const int Deleters = 9; // each deletes a chain of a items while the transaction runs: 10 callers

    /// <summary>
    /// DeleteItems racing a TransactWriteItems over the same items never leave a torn pair: the
    /// transaction updates every item or, cancelled for TransactionConflict, none, and each delete's
    /// outcome and old image match the final item under one serial order of the two.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/transaction-apis.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-racing-write-transaction-never-leaves-a-torn-pair")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txdel-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        // Sequential control: the delete first, then the transaction, which upserts a fresh item.
        await ddb.PutItemAsync(table, Seed("ctl-a"));
        await ddb.PutItemAsync(table, Seed("ctl-b"));
        var gone = await Delete(ddb, table, "ctl-a");
        Ensure(Py.Equal(gone.Attributes, Seed("ctl-a")), $"delete old image was {Py.Repr(gone.Attributes)}");
        await ddb.TransactWriteItemsAsync(Bump(table, ["ctl-a", "ctl-b"]));
        var fresh = Item(("pk", S("ctl-a")), ("v", N("1")));
        var gotA = await Read(ddb, table, "ctl-a");
        var gotB = await Read(ddb, table, "ctl-b");
        Ensure(Py.Equal(gotA, fresh), $"an update after the delete stored {Py.Repr(gotA)}, expected {Py.Repr(fresh)}");
        Ensure(Py.Equal(gotB, Seed("ctl-b").With(("v", N("1")))), $"control item b is {Py.Repr(gotB)}");

        for (var r = 0; r < Rounds; r++)
        {
            await Race(ctx, ddb, table, r);
        }
    }

    private static Dictionary<string, AttributeValue> Seed(string key) =>
        Item(("pk", S(key)), ("payload", S("original")), ("v", N("0")));

    /// <summary>The transaction: set v=1 on every item, unconditionally.</summary>
    private static TransactWriteItemsRequest Bump(string table, IEnumerable<string> keys) => new()
    {
        TransactItems =
        [
            .. keys.Select(k => new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = table,
                    Key = Item(("pk", S(k))),
                    UpdateExpression = "SET v = :one",
                    ExpressionAttributeValues = Item((":one", N("1"))),
                },
            }),
        ],
    };

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.ConsistentItem(table, Item(("pk", S(key))));

    private static Task<DeleteItemResponse> Delete(IAmazonDynamoDB ddb, string table, string key) =>
        ddb.DeleteItemAsync(new DeleteItemRequest { TableName = table, Key = Item(("pk", S(key))), ReturnValues = ReturnValue.ALL_OLD });

    /// <summary>One round: the transaction starts once a delete has landed, while the other deletes still run.</summary>
    private static async Task Race(FidelityContext ctx, IAmazonDynamoDB ddb, string table, int r)
    {
        var pairs = Enumerable.Range(0, Pairs).Select(i => (A: $"race{r}-{i}-a", B: $"race{r}-{i}-b")).ToList();
        var keys = pairs.SelectMany(pair => new[] { pair.A, pair.B }).ToList();
        foreach (var k in keys)
        {
            await ddb.PutItemAsync(table, Seed(k));
        }

        var transactionFinished = false;
        AwsError? tx = null;
        var outcome = new Dictionary<string, (Dictionary<string, AttributeValue>? Old, AwsError? Refused)>(StringComparer.Ordinal);
        var gate = new StartLine(Deleters);
        var landed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task Transact()
        {
            await FidelityTime.WaitAsync(landed.Task, TimeSpan.FromSeconds(30));
            tx = await FidelityContext.CaptureError(() => ddb.TransactWriteItemsAsync(Bump(table, keys)));
            transactionFinished = true;
        }

        async Task DeleteChain(List<string> chain)
        {
            await gate.Wait(ctx.CancellationToken);
            foreach (var key in chain)
            {
                var (old, error) = await FidelityContext.Capture(() => Delete(ddb, table, key));
                outcome[key] = (old?.Attributes, error);
                landed.TrySetResult();
            }
        }

        var aKeys = pairs.Select(pair => pair.A).ToList();
        using (ctx.Concurrently())
        {
            List<Task> racers =
            [
                .. Enumerable.Range(0, Deleters).Select(j => FidelityTime.Run(() => DeleteChain([.. aKeys.Where((_, i) => i % Deleters == j)]))),
                FidelityTime.Run(Transact),
            ];
            await Task.WhenAll(racers);
        }

        var missing = aKeys.Where(k => !outcome.ContainsKey(k)).ToList();
        if (!transactionFinished)
        {
            missing.Insert(0, "tx");
        }

        Ensure(missing.Count == 0, $"round {r}: racers {Py.Repr(missing)} did not finish");

        var committed = tx is null;
        if (tx is not null)
        {
            var reasons = (tx.CancellationReasons() ?? []).Select(x => x.Code).ToList();
            Ensure(
                tx.Code == "TransactionCanceledException",
                $"round {r}: the transaction was refused with {Py.Repr(tx.Code)}");
            Ensure(
                reasons.Count == keys.Count && reasons.Contains("TransactionConflict"),
                $"round {r}: the cancelled transaction gave reasons {Py.Repr(reasons)}");
            Ensure(
                reasons.All(c => c is "TransactionConflict" or "None"),
                $"round {r}: the cancelled transaction gave reasons {Py.Repr(reasons)}");
        }

        foreach (var (a, b) in pairs)
        {
            var finalA = await Read(ddb, table, a);
            var finalB = await Read(ddb, table, b);
            var wantB = committed ? Seed(b).With(("v", N("1"))) : Seed(b);
            Ensure(
                Py.Equal(finalB, wantB),
                $"round {r}: transaction committed={Py.Repr(committed)}, but {b} is {Py.Repr(finalB)}, " +
                $"expected {Py.Repr(wantB)}");

            var bumpedA = Seed(a).With(("v", N("1")));
            var (old, refused) = outcome[a];
            if (refused is not null)
            {
                Ensure(
                    refused.Code == "TransactionConflictException",
                    $"round {r}: the delete of {a} was refused with {Py.Repr(refused.Code)}");
                var wantA = committed ? bumpedA : Seed(a);
                Ensure(
                    Py.Equal(finalA, wantA),
                    $"round {r}: the delete of {a} was refused, but {a} is {Py.Repr(finalA)}, " +
                    $"expected {Py.Repr(wantA)}");
            }
            else if (!committed)
            {
                // The transaction wrote nothing, so the delete removed the seeded item for good.
                Ensure(Py.Equal(old, Seed(a)), $"round {r}: the delete of {a} removed {Py.Repr(old)}");
                Ensure(finalA is null, $"round {r}: {a} survived its delete as {Py.Repr(finalA)}");
            }
            else if (Py.Equal(old, bumpedA))
            {
                // The delete saw the transaction's write, so it ran second and nothing remains.
                Ensure(finalA is null, $"round {r}: {a} survived a later delete as {Py.Repr(finalA)}");
            }
            else
            {
                // The delete ran first; the transaction's update then creates a fresh item.
                Ensure(Py.Equal(old, Seed(a)), $"round {r}: the delete of {a} removed {Py.Repr(old)}");
                var freshA = Item(("pk", S(a)), ("v", N("1")));
                Ensure(
                    Py.Equal(finalA, freshA),
                    $"round {r}: the delete of {a} ran first, but {a} is {Py.Repr(finalA)}, " +
                    $"expected {Py.Repr(freshA)}");
            }
        }
    }
}
