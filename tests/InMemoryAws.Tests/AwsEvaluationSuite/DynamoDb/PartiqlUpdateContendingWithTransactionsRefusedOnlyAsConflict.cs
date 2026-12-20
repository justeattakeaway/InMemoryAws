// Translated from behavioral/dynamodb/check_partiql_update_contending_with_transactions_refused_only_as_conflict.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-contending-with-transactions-refused-only-as-conflict</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateContendingWithTransactionsRefusedOnlyAsConflict
{
    private const string Check = "partiql-update-contending-with-transactions-refused-only-as-conflict";
    private const string Conflict = "TransactionConflictException";
    private const string ConflictMessage = "Transaction is ongoing for the item";
    private const string Cancelled = "TransactionCanceledException";
    private const string Hot = "counter#hot";
    // Items each transaction writes beside the contended counter.
    private const int SideItems = 4;
    private const int TxnCallers = 5;
    private const int StatementCallers = 5;
    // At most this many contention rounds; the loop ends at the first refused statement.
    private const int MaxRounds = 4;

    /// <summary>
    /// A PartiQL UPDATE contending with TransactWriteItems on the same item is refused only with
    /// TransactionConflictException and its exact message, a losing transaction writes none of its
    /// items, and the counter equals the committed increments exactly.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-contending-with-transactions-refused-only-as-conflict")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var setup = ctx.Dynamo;
        // One attempt per call, so each refusal is observed rather than retried away.
        var racer = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-pql-race-");
        await setup.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(setup, table, waitMaxAttempts: 90));
        await setup.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await setup.PutItemAsync(table, Item(("pk", S(Hot)), ("hits", N("0"))));

        var statement = $"UPDATE \"{table}\" SET hits = hits + ? WHERE pk = ?";
        List<AttributeValue> Params() => [N("1"), S(Hot)];

        List<TransactWriteItem> Transaction(string tag)
        {
            List<TransactWriteItem> items =
            [
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = Item(("pk", S(Hot))),
                        UpdateExpression = "ADD hits :one",
                        ExpressionAttributeValues = Item((":one", N("1"))),
                    },
                },
            ];
            items.AddRange(Enumerable.Range(0, SideItems).Select(j => new TransactWriteItem
            {
                Put = new Put { TableName = table, Item = Item(("pk", S($"side#{tag}#{j}"))) },
            }));
            return items;
        }

        // Positive control: uncontended, the statement and the transaction each add one.
        await racer.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = statement, Parameters = Params() });
        await racer.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Transaction("control") });
        var hits = (await setup.ConsistentItem(table, Item(("pk", S(Hot)))))!["hits"].N;
        Ensure(hits == "2", $"one statement and one transaction must leave hits at 2, got {Py.Repr(hits)}");

        async Task<(string Kind, string Tag, (string? Code, string? Message)? Err)> Call((string Kind, string Tag) job)
        {
            var error = await FidelityContext.CaptureError(() => job.Kind == "txn"
                ? racer.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Transaction(job.Tag) })
                : racer.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = statement, Parameters = Params() }));
            return (job.Kind, job.Tag, error is null ? null : (error.Code, error.Message));
        }

        var outcomes = new List<(string Kind, string Tag, (string? Code, string? Message)? Err)>();
        for (var rnd = 0; rnd < MaxRounds; rnd++)
        {
            var jobs = new List<(string Kind, string Tag)>();
            for (var i = 0; i < Math.Max(TxnCallers, StatementCallers); i++)
            {
                if (i < TxnCallers)
                {
                    jobs.Add(("txn", $"r{rnd}c{i}"));
                }

                if (i < StatementCallers)
                {
                    jobs.Add(("stmt", $"r{rnd}s{i}"));
                }
            }

            using (ctx.Concurrently())
            {
                outcomes.AddRange(await Task.WhenAll(jobs.Select(job => FidelityTime.Run(() => Call(job)))));
            }

            if (outcomes.Any(o => o.Kind == "stmt" && o.Err is not null))
            {
                break;
            }
        }

        var stmtErrors = outcomes.Where(o => o.Kind == "stmt" && o.Err is not null).Select(o => o.Err!.Value).ToList();
        var odd = stmtErrors.Where(e => e != (Conflict, ConflictMessage)).Distinct().ToList();
        Ensure(
            odd.Count == 0,
            $"a contended PartiQL UPDATE is refused only as {Py.Repr((Conflict, ConflictMessage))}; got {Py.Repr(odd)}");
        (string?, string?) expectedCancel = (Cancelled, CancelMessage(SideItems + 1));
        var txnErrors = outcomes.Where(o => o.Kind == "txn" && o.Err is not null).Select(o => o.Err!.Value).Distinct().ToList();
        Ensure(
            txnErrors.Count == 0 || txnErrors.SequenceEqual([expectedCancel]),
            $"a transaction losing on the counter is cancelled as {Py.Repr(expectedCancel)}; got {Py.Repr(txnErrors)}");
        var committed = outcomes.Where(o => o.Kind == "txn" && o.Err is null).Select(o => o.Tag).ToList();
        var lost = outcomes.Where(o => o.Kind == "txn" && o.Err is not null).Select(o => o.Tag).ToList();
        var side = committed.Concat(lost).SelectMany(tag => Enumerable.Range(0, SideItems).Select(j => $"side#{tag}#{j}")).ToHashSet();
        var stored = await StoredKeys(setup, table, Sorted(side));
        var want = committed.SelectMany(tag => Enumerable.Range(0, SideItems).Select(j => $"side#{tag}#{j}")).ToHashSet();
        Ensure(
            stored.SetEquals(want),
            $"committed transactions write every side item and cancelled ones none: missing " +
            $"{Py.Repr(Sorted(want.Except(stored)))}, unexpected {Py.Repr(Sorted(stored.Except(want)))}");
        var accepted = outcomes.Count(o => o.Err is null);
        hits = (await setup.ConsistentItem(table, Item(("pk", S(Hot)))))!["hits"].N;
        Ensure(
            hits == (2 + accepted).ToString(CultureInfo.InvariantCulture),
            $"the counter must equal the control plus every accepted call ({2 + accepted}), got " +
            $"{Py.Repr(hits)} with {stmtErrors.Count} refused statements and {lost.Count} cancelled " +
            "transactions");
    }

    /// <summary>The cancellation text when only the first of <paramref name="items"/> items conflicted.</summary>
    private static string CancelMessage(int items) =>
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        $"[{string.Join(", ", new[] { "TransactionConflict" }.Concat(Enumerable.Repeat("None", items - 1)))}]";

    /// <summary>The subset of <paramref name="keys"/> present in <paramref name="table"/>, read strongly consistent.</summary>
    private static async Task<HashSet<string>> StoredKeys(IAmazonDynamoDB ddb, string table, List<string> keys)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Dictionary<string, KeysAndAttributes>
        {
            [table] = new KeysAndAttributes { Keys = [.. keys.Select(k => Item(("pk", S(k))))], ConsistentRead = true, ProjectionExpression = "pk" },
        };
        for (var i = 0; i < 8; i++)
        {
            var got = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = pending });
            found.UnionWith((got.Responses?.GetValueOrDefault(table) ?? []).Select(item => item["pk"].S));
            pending = got.UnprocessedKeys ?? [];
            if (pending.Count == 0)
            {
                return found;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"BatchGetItem left keys unprocessed after 8 reads: {Py.Repr(pending)}");
    }
}
