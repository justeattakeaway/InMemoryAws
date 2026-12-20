// Translated from behavioral/dynamodb/check_put_item_racing_write_transaction_any_refusal_is_transaction_conflict.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-racing-write-transaction-any-refusal-is-transaction-conflict</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemRacingWriteTransactionAnyRefusalIsTransactionConflict
{
    private const string Check = "put-item-racing-write-transaction-any-refusal-is-transaction-conflict";
    private static readonly (string?, string?) ConflictError = ("TransactionConflictException", "Transaction is ongoing for the item");
    private const int Lanes = 7;
    private const int BatchPad = 93;
    private const int MaxRounds = 6;

    /// <summary>
    /// PutItems racing a TransactWriteItems on the same items end in a serialized order: any put
    /// refused is refused with TransactionConflictException and leaves the item as it was, an accepted
    /// one replaces it, and the transaction's writes land all together or not at all.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbTransactionConflicts, "transactions never overlap a put, so no put is ever refused TransactionConflictException and the race is never observed")]
    [DisplayName("dynamodb.put-item-racing-write-transaction-any-refusal-is-transaction-conflict")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-txput-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var refusedTotal = 0;
        for (var roundNo = 0; roundNo < MaxRounds; roundNo++)
        {
            await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new()
                {
                    [table] = [.. Enumerable.Range(0, Lanes).Select(lane => new WriteRequest
                    {
                        PutRequest = new PutRequest { Item = WithKey(roundNo, lane, ("origin", S("seed"))) },
                    })],
                },
            });
            var (txnError, putErrors) = await Race(ctx, ddb, table, roundNo);
            if (txnError is not null)
            {
                var reasons = (txnError.CancellationReasons() ?? []).Select(r => r.Code ?? "None").ToList();
                Ensure(txnError.Code == "TransactionCanceledException", $"the transaction failed with {Py.Repr(txnError.CodeAndMessage())}");
                Ensure(reasons.Count == Lanes + BatchPad, $"the cancellation listed {reasons.Count} reasons for {Lanes + BatchPad} actions");
                Ensure(
                    reasons.Where(c => c != "None").ToHashSet().SetEquals(["TransactionConflict"]),
                    $"the cancellation reasons were {Py.Repr(Sorted(reasons.Distinct()))}");
            }

            var pads = await PadCount(ddb, table, roundNo);
            var expectedPads = txnError is not null ? 0 : BatchPad;
            Ensure(
                pads == expectedPads,
                $"{pads} of {BatchPad} pad items exist after a transaction that " +
                (txnError is not null ? "was cancelled" : "committed"));
            for (var lane = 0; lane < putErrors.Length; lane++)
            {
                var err = putErrors[lane];
                var got = await ddb.ConsistentItem(table, Key(roundNo, lane));
                Ensure(got is not null, $"lane {lane} of round {roundNo} has no item at all");
                if (err is null)
                {
                    Ensure(
                        Py.Equal(got.GetValueOrDefault("writer"), S($"put-{roundNo}-{lane}")),
                        $"an accepted put did not replace lane {lane}: item is {Py.Repr(got)}");
                    Ensure(!got.ContainsKey("origin"), $"an accepted put kept the seed attribute: {Py.Repr(got)}");
                    continue;
                }

                refusedTotal++;
                Ensure(
                    err.CodeAndMessage() == ConflictError,
                    $"a put on a transaction-held item was refused with {Py.Repr(err.CodeAndMessage())}, expected {Py.Repr(ConflictError)}");
                Ensure(Py.Equal(got.GetValueOrDefault("origin"), S("seed")), $"a refused put changed lane {lane}: item is {Py.Repr(got)}");
                Ensure(!got.ContainsKey("writer"), $"a refused put's value landed on lane {lane}: {Py.Repr(got)}");
                if (txnError is null)
                {
                    Ensure(
                        Py.Equal(got.GetValueOrDefault("txn_round"), N(roundNo.ToString(CultureInfo.InvariantCulture))),
                        $"the committed transaction's update is missing on lane {lane}: {Py.Repr(got)}");
                }
            }

            if (refusedTotal > 0)
            {
                break;
            }
        }

        Ensure(
            refusedTotal > 0,
            $"no put was refused in {MaxRounds} rounds, so the race with the transaction " +
            "was never observed");
        // With no transaction in flight, the identical put on the same lane item succeeds.
        Ensure(await Put(ddb, table, 0, 0) is null, "a put with no transaction in flight was refused");
        var after = (await ddb.ConsistentItem(table, Key(0, 0)))!;
        Ensure(
            after.Keys.ToHashSet().SetEquals(["pk", "writer"]) && Py.Equal(after["writer"], S("put-0-0")),
            $"the uncontended put did not replace the item: {Py.Repr(after)}");
    }

    private static Dictionary<string, AttributeValue> Key(int roundNo, int lane) => Item(("pk", S($"lane-{roundNo}-{lane}")));

    private static Dictionary<string, AttributeValue> WithKey(int roundNo, int lane, (string Name, AttributeValue Value) extra)
    {
        var item = Key(roundNo, lane);
        item[extra.Name] = extra.Value;
        return item;
    }

    /// <summary>One write transaction over every lane item of the round plus pad items it creates.</summary>
    private static Task<AwsError?> Transaction(IAmazonDynamoDB ddb, string table, int roundNo)
    {
        var round = N(roundNo.ToString(CultureInfo.InvariantCulture));
        var actions = Enumerable.Range(0, Lanes).Select(lane => new TransactWriteItem
        {
            Update = new Update
            {
                TableName = table,
                Key = Key(roundNo, lane),
                UpdateExpression = "SET txn_round = :r",
                ExpressionAttributeValues = Item((":r", round)),
            },
        }).Concat(Enumerable.Range(0, BatchPad).Select(i => new TransactWriteItem
        {
            Put = new Put { TableName = table, Item = Item(("pk", S($"pad-{roundNo}-{i}")), ("txn_round", round)) },
        })).ToList();
        return FidelityContext.CaptureError(() => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = actions }));
    }

    /// <summary>A plain PutItem replacing the lane item; returns the error or null.</summary>
    private static Task<AwsError?> Put(IAmazonDynamoDB ddb, string table, int roundNo, int lane) =>
        FidelityContext.CaptureError(() => ddb.PutItemAsync(table, WithKey(roundNo, lane, ("writer", S($"put-{roundNo}-{lane}")))));

    /// <summary>How many of the round's pad items a consistent BatchGetItem finds.</summary>
    private static async Task<int> PadCount(IAmazonDynamoDB ddb, string table, int roundNo)
    {
        var pending = new Dictionary<string, KeysAndAttributes>
        {
            [table] = new KeysAndAttributes
            {
                Keys = [.. Enumerable.Range(0, BatchPad).Select(i => Item(("pk", S($"pad-{roundNo}-{i}"))))],
                ConsistentRead = true,
                ProjectionExpression = "pk",
            },
        };
        var found = 0;
        for (var i = 0; i < 10; i++)
        {
            var output = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = pending });
            found += output.Responses?.GetValueOrDefault(table)?.Count ?? 0;
            pending = output.UnprocessedKeys ?? [];
            if (pending.Count == 0)
            {
                return found;
            }
        }

        throw Fail($"BatchGetItem left keys unprocessed after 10 calls: {Py.Repr(pending)}");
    }

    private static async Task<(AwsError? Txn, AwsError?[] Puts)> Race(FidelityContext ctx, IAmazonDynamoDB ddb, string table, int roundNo)
    {
        var gate = new AsyncBarrier(Lanes + 1);

        async Task<AwsError?> StartTxn()
        {
            await gate.SignalAndWait(ctx.CancellationToken);
            return await Transaction(ddb, table, roundNo);
        }

        async Task<AwsError?> StartPut(int lane)
        {
            await gate.SignalAndWait(ctx.CancellationToken);
            // fixed-wait: spreads the puts across the transaction's commit window
            await FidelityTime.Delay(TimeSpan.FromSeconds(0.02 * (lane + 1)));
            return await Put(ddb, table, roundNo, lane);
        }

        using (ctx.Concurrently())
        {
            var txn = FidelityTime.Run(StartTxn);
            var puts = Enumerable.Range(0, Lanes).Select(lane => FidelityTime.Run(() => StartPut(lane))).ToList();
            return (await txn, await Task.WhenAll(puts));
        }
    }

    /// <summary><c>threading.Barrier</c>: every participant waits until all have arrived.</summary>
    private sealed class AsyncBarrier(int participants)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining = participants;

        public Task SignalAndWait(CancellationToken cancellationToken)
        {
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _all.TrySetResult();
            }

            return _all.Task.WaitAsync(cancellationToken);
        }
    }
}
