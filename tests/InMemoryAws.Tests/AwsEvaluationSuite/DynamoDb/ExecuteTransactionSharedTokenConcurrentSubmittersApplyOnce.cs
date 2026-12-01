// Translated from behavioral/dynamodb/check_execute_transaction_shared_token_concurrent_submitters_apply_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-shared-token-concurrent-submitters-apply-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionSharedTokenConcurrentSubmittersApplyOnce
{
    private const string Check = "execute-transaction-shared-token-concurrent-submitters-apply-once";
    private const int Callers = 5;
    private const int KeysPerTxn = 25;
    private const int Attempts = 3;
    private const string InProgress = "Transaction from previous request is still in progress";

    /// <summary>
    /// One ClientRequestToken sent by several concurrent ExecuteTransaction callers commits once:
    /// every item is incremented exactly once, a caller succeeds, and any caller refused while the
    /// transaction runs gets TransactionInProgressException with its documented message.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-shared-token-concurrent-submitters-apply-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // Each submission is sent exactly once, so a refusal reaches the check instead of a retry.
        var once = ctx.DynamoClient(maxAttempts: 1);
        var ddb = ctx.Dynamo;

        var table = FidelityContext.UniqueName("sim2real-ettok-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var statement = $"UPDATE \"{table}\" SET applied = applied + ? WHERE pk = ?";
        var refused = new List<(string? Code, string? Message)>();
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var keys = Enumerable.Range(0, KeysPerTxn).Select(i => $"a{attempt}-k{i:00}").ToList();
            var written = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new(StringComparer.Ordinal)
                {
                    [table] = SeededTable.Puts(keys.Select(k => Item(("pk", S(k)), ("applied", N("0"))))),
                },
            });
            Ensure(
                written.UnprocessedItems is not { Count: > 0 },
                $"seeding attempt {attempt} left {written.UnprocessedItems?.GetValueOrDefault(table)?.Count ?? 0} items unprocessed");
            var token = Guid.NewGuid().ToString();
            var txn = keys.Select(k => new ParameterizedStatement { Statement = statement, Parameters = [N("1"), S(k)] }).ToList();

            async Task<(string? Code, string? Message)?> Submit()
            {
                var error = await FidelityContext.CaptureError(() => once.ExecuteTransactionAsync(new ExecuteTransactionRequest
                {
                    TransactStatements = txn,
                    ClientRequestToken = token,
                }));
                return error is null ? null : (error.Code, error.Message);
            }

            (string? Code, string? Message)?[] outcomes;
            using (ctx.Concurrently())
            {
                outcomes = await Task.WhenAll(Enumerable.Range(0, Callers).Select(_ => FidelityTime.Run(Submit, cancellationToken)));
            }

            var losers = outcomes.Where(o => o is not null).Select(o => o!.Value).ToList();
            refused.AddRange(losers);
            Ensure(losers.Count < Callers, $"attempt {attempt}: every one of {Callers} submissions was refused: {Py.Repr(losers)}");

            var stored = await ddb.BatchGetItemAsync(new BatchGetItemRequest
            {
                RequestItems = new(StringComparer.Ordinal)
                {
                    [table] = new KeysAndAttributes { Keys = [.. keys.Select(k => Item(("pk", S(k))))], ConsistentRead = true },
                },
            });
            Ensure(stored.UnprocessedKeys is not { Count: > 0 }, $"attempt {attempt}: reads were left unprocessed");
            var counts = stored.Responses[table].ToDictionary(it => it["pk"].S, it => it["applied"].N, StringComparer.Ordinal);
            var wrong = counts.Where(kv => kv.Value != "1").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            Ensure(
                counts.Count == KeysPerTxn && wrong.Count == 0,
                $"attempt {attempt}: {counts.Count} of {KeysPerTxn} items read back and " +
                $"{wrong.Count} were applied other than once: {Py.Repr(Sorted(wrong.Values.Distinct()))}; one " +
                $"token sent by {Callers} callers must commit exactly once");
        }

        var odd = refused.Where(o => o != ("TransactionInProgressException", InProgress)).ToList();
        Ensure(
            odd.Count == 0,
            $"a concurrent submission of one token may be refused only as an in-progress transaction; got {Py.Repr(odd)}");
    }
}
