// Translated from behavioral/dynamodb/check_batch_execute_statement_26_updates_rejected_and_none_applied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.RegularExpressions;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-26-updates-rejected-and-none-applied</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class BatchExecuteStatement26UpdatesRejectedAndNoneApplied
{
    private const string Check = "batch-execute-statement-26-updates-rejected-and-none-applied";
    private const int Rows = 26;

    private static string Key(int n) => $"acct-{n:00}";

    /// <summary>
    /// A PartiQL batch of 26 updates to existing items is refused whole and changes no item, while
    /// the same updates sent as 25 plus 1 all apply: the 25-statement cap binds updates too.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-26-updates-rejected-and-none-applied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bes-cap-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        for (var n = 0; n < Rows; n++)
        {
            await ddb.PutItemAsync(table, Item(("acct", S(Key(n))), ("balance", N("100"))));
        }

        var seeded = Enumerable.Range(0, Rows).ToDictionary(Key, _ => "100");
        Ensure(Same(await Balances(ddb, table), seeded), "the seeded rows did not all read back at balance 100");

        var batch = Enumerable.Range(0, Rows).Select(n => Credit(table, n)).ToList();
        var error = await Refusal(
            () => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = batch }),
            got => $"the call was expected to be refused but returned {got}");
        var (code, message) = (error.Code, error.Message ?? "");
        const string Expected =
            "1 validation error detected: Value '<statements>' at 'statements' failed to satisfy constraint: " +
            "Member must have length less than or equal to 25";
        var shown = WithoutEcho(message);
        Ensure(
            (code, shown) == ("ValidationException", Expected),
            $"a 26-update batch gave {Py.Repr(code)} {Py.Repr(shown[..Math.Min(300, shown.Length)])}");
        var afterRefusal = await Balances(ddb, table);
        Ensure(
            Same(afterRefusal, seeded),
            $"the refused batch changed rows: {Py.Repr(Sorted(seeded.Keys.Where(k => afterRefusal.GetValueOrDefault(k) != "100")))}");

        var head = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = batch[..25] })).Responses;
        var headErrors = head.Where(r => r.Error is not null).Select(Shown).ToList();
        Ensure(head.Count == 25 && headErrors.Count == 0, $"the first 25 updates did not all succeed: {Py.Repr(headErrors)}");
        var tail = (await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = batch[25..] })).Responses;
        Ensure(tail.Count == 1 && tail[0].Error is null, $"the 26th update alone failed: {Py.Repr(tail.Select(Shown).ToList())}");

        var credited = Enumerable.Range(0, Rows).ToDictionary(Key, _ => "105");
        var final = await Balances(ddb, table);
        Ensure(
            Same(final, credited),
            $"after 25 + 1 updates rows differ from 105: " +
            $"{Py.Repr(final.Where(e => e.Value != "105").ToDictionary(e => e.Key, e => e.Value))}, missing {Py.Repr(Sorted(credited.Keys.Except(final.Keys)))}");
    }

    private static BatchStatementRequest Credit(string table, int n) => new()
    {
        Statement = $"UPDATE \"{table}\" SET balance = balance + ? WHERE acct = ?",
        Parameters = [N("5"), S(Key(n))],
    };

    private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(e => b.TryGetValue(e.Key, out var v) && v == e.Value);

    /// <summary>key -> balance for every stored row, strongly consistent.</summary>
    private static async Task<Dictionary<string, string>> Balances(IAmazonDynamoDB ddb, string table)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var request = new ScanRequest { TableName = table, ConsistentRead = true };
        while (true)
        {
            var page = await ddb.ScanAsync(request);
            foreach (var i in page.Items)
            {
                found[i["acct"].S] = i["balance"].N;
            }

            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                return found;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }
    }

    /// <summary>The message with the echoed request list, an internal rendering of the input, elided.</summary>
    private static string WithoutEcho(string message) => EchoPattern().Replace(message, "$1<statements>$2", 1);

    [GeneratedRegex("^(1 validation error detected: Value ').*(' at 'statements')", RegexOptions.Singleline)]
    private static partial Regex EchoPattern();

    private static Dictionary<string, object?> Shown(BatchStatementResponse r)
    {
        var slot = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (r.Error is { } e)
        {
            slot["Error"] = new Dictionary<string, object?> { ["Code"] = e.Code, ["Message"] = e.Message };
        }

        if (r.TableName is not null)
        {
            slot["TableName"] = r.TableName;
        }

        return slot;
    }
}
