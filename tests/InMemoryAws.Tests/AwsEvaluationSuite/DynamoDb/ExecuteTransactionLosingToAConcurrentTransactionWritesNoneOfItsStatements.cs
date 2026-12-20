// Translated from behavioral/dynamodb/check_execute_transaction_losing_to_a_concurrent_transaction_writes_none_of_its_statements.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-losing-to-a-concurrent-transaction-writes-none-of-its-statements</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionLosingToAConcurrentTransactionWritesNoneOfItsStatements
{
    private const string Check = "execute-transaction-losing-to-a-concurrent-transaction-writes-none-of-its-statements";
    private const string AccountKey = "ledger#main";
    // Rows each PartiQL transaction inserts beside its update of the shared ledger row.
    private const int RowsPerTx = 3;
    private const int PartiqlCallers = 5;
    private const int ClassicCallers = 5;
    // Upper bound on contention rounds; the loop ends once a PartiQL transaction is cancelled.
    private const int MaxRounds = 4;

    /// <summary>
    /// A PartiQL ExecuteTransaction that loses a shared row to a concurrent TransactWriteItems is
    /// cancelled with TransactionCanceledException naming TransactionConflict on that statement only,
    /// and inserts none of its other rows; the ledger counts exactly the committed transactions.
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbTransactionConflicts, "transactions never overlap, so no PartiQL transaction is ever cancelled for TransactionConflict and the losing case is never observed")]
    [DisplayName("dynamodb.execute-transaction-losing-to-a-concurrent-transaction-writes-none-of-its-statements")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var owner = ctx.Dynamo;
        // One attempt each: a cancelled transaction must surface, not be retried.
        var ddb = ctx.DynamoClient(maxAttempts: 1);
        var table = FidelityContext.UniqueName("sim2real-ddb-etx-race-");
        await owner.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(owner, table, waitMaxAttempts: 90));
        await owner.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        await owner.PutItemAsync(table, Item(("pk", S(AccountKey)), ("posted", N("0"))));

        List<ParameterizedStatement> PartiqlTx(string label)
        {
            List<ParameterizedStatement> stmts =
            [
                new() { Statement = $"UPDATE \"{table}\" SET posted = posted + ? WHERE pk = ?", Parameters = [N("1"), S(AccountKey)] },
            ];
            stmts.AddRange(Enumerable.Range(0, RowsPerTx).Select(k => new ParameterizedStatement
            {
                Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?}}",
                Parameters = [S($"entry#{label}#{k}")],
            }));
            return stmts;
        }

        List<TransactWriteItem> Classic() =>
        [
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = table,
                    Key = Item(("pk", S(AccountKey))),
                    UpdateExpression = "ADD posted :one",
                    ExpressionAttributeValues = Item((":one", N("1"))),
                },
            },
        ];

        // Positive control: alone, the PartiQL transaction commits all of its statements.
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = PartiqlTx("alone") });
        var held = await RowsHeld(owner, table, [.. Enumerable.Range(0, RowsPerTx).Select(k => $"entry#alone#{k}")]);
        Ensure(held.Count == RowsPerTx, $"the uncontended transaction inserted {Py.Repr(Sorted(held))}");

        async Task<(string Kind, string Label, (string? Code, string? Message)? Err)> Attempt((string Kind, string Label) job)
        {
            var error = await FidelityContext.CaptureError(() => job.Kind == "partiql"
                ? ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = PartiqlTx(job.Label) })
                : ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Classic() }));
            return (job.Kind, job.Label, error is null ? null : (error.Code, error.Message));
        }

        var log = new List<(string Kind, string Label, (string? Code, string? Message)? Err)>();
        for (var rnd = 0; rnd < MaxRounds; rnd++)
        {
            var jobs = Enumerable.Range(0, PartiqlCallers).Select(i => ("partiql", $"p{rnd}-{i}"))
                .Concat(Enumerable.Range(0, ClassicCallers).Select(i => ("classic", $"c{rnd}-{i}")))
                .ToList();
            using (ctx.Concurrently())
            {
                log.AddRange(await Task.WhenAll(jobs.Select(job => FidelityTime.Run(() => Attempt(job)))));
            }

            if (log.Any(entry => entry.Kind == "partiql" && entry.Err is not null))
            {
                break;
            }
        }

        var wantPartiql = Cancelled(RowsPerTx + 1);
        var partiqlErrors = log.Where(e => e.Kind == "partiql" && e.Err is not null).Select(e => e.Err!.Value).Distinct().ToList();
        Ensure(
            partiqlErrors.Count > 0,
            $"no PartiQL transaction was cancelled in {MaxRounds} rounds, so the losing case " +
            "was never observed");
        Ensure(
            partiqlErrors.SequenceEqual([wantPartiql]),
            $"a losing PartiQL transaction is refused as {Py.Repr(wantPartiql)}, got {Py.Repr(partiqlErrors)}");
        var wantClassic = Cancelled(1);
        var classicErrors = log.Where(e => e.Kind == "classic" && e.Err is not null).Select(e => e.Err!.Value).Distinct().ToList();
        Ensure(
            classicErrors.Count == 0 || classicErrors.SequenceEqual([wantClassic]),
            $"a losing TransactWriteItems is refused as {Py.Repr(wantClassic)}, got {Py.Repr(classicErrors)}");

        var won = log.Where(e => e.Kind == "partiql" && e.Err is null).Select(e => e.Label).ToList();
        var lost = log.Where(e => e.Kind == "partiql" && e.Err is not null).Select(e => e.Label).ToList();
        var every = won.Concat(lost).SelectMany(label => Enumerable.Range(0, RowsPerTx).Select(k => $"entry#{label}#{k}")).ToList();
        held = await RowsHeld(owner, table, every);
        var expect = won.SelectMany(label => Enumerable.Range(0, RowsPerTx).Select(k => $"entry#{label}#{k}")).ToHashSet();
        Ensure(
            held.SetEquals(expect),
            $"committed transactions insert all their rows, cancelled ones none: missing " +
            $"{Py.Repr(Sorted(expect.Except(held)))}, unexpected {Py.Repr(Sorted(held.Except(expect)))}");

        var committed = 1 + log.Count(e => e.Err is null);
        var ledger = (await owner.ConsistentItem(table, Item(("pk", S(AccountKey)))))!["posted"].N;
        Ensure(
            ledger == committed.ToString(CultureInfo.InvariantCulture),
            $"the ledger must count every committed transaction ({committed}), got {Py.Repr(ledger)} " +
            $"with {lost.Count} cancelled PartiQL transactions");
    }

    /// <summary>The refusal when only the first of <paramref name="statements"/> conflicted.</summary>
    private static (string? Code, string? Message) Cancelled(int statements)
    {
        var reasons = string.Join(", ", new[] { "TransactionConflict" }.Concat(Enumerable.Repeat("None", statements - 1)));
        return ("TransactionCanceledException",
            $"Transaction cancelled, please refer cancellation reasons for specific reasons [{reasons}]");
    }

    /// <summary>The members of <paramref name="keys"/> stored in <paramref name="table"/>, read with ConsistentRead.</summary>
    private static async Task<HashSet<string>> RowsHeld(IAmazonDynamoDB ddb, string table, List<string> keys)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        var ask = new Dictionary<string, KeysAndAttributes>
        {
            [table] = new KeysAndAttributes { Keys = [.. keys.Select(k => Item(("pk", S(k))))], ConsistentRead = true },
        };
        for (var i = 0; i < 8; i++)
        {
            var output = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = ask });
            held.UnionWith((output.Responses?.GetValueOrDefault(table) ?? []).Select(r => r["pk"].S));
            ask = output.UnprocessedKeys ?? [];
            if (ask.Count == 0)
            {
                return held;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        throw Fail($"BatchGetItem still had unprocessed keys after 8 reads: {Py.Repr(ask)}");
    }
}
