// Translated from behavioral/dynamodb/check_batch_get_item_request_items_over_100_tables_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-get-item-request-items-over-100-tables-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchGetItemRequestItemsOver100TablesRejected
{
    private const string Check = "batch-get-item-request-items-over-100-tables-rejected";

    private static Dictionary<string, AttributeValue> StoredItem() => Item(("id", S("crate-3")), ("weight", N("41")));

    /// <summary>
    /// BatchGetItem accepts a RequestItems map of 1 to 100 tables and refuses an empty map or one
    /// with 101 tables on its size alone, before it looks any table up.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-get-item-request-items-over-100-tables-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK refuses an empty map locally; the service's own answer is what is graded. (The
        // .NET SDK doesn't validate client-side.)
        var table = FidelityContext.UniqueName("sim2real-bgmap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, 180, _ => "table not ACTIVE after 180s");
        await ddb.PutItemAsync(table, StoredItem());

        Dictionary<string, List<Dictionary<string, AttributeValue>>> Want() => new(StringComparer.Ordinal) { [table] = [StoredItem()] };

        var one = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(table, []) });
        Ensure(Py.Equal(one.Responses, Want()), $"one-table batch returned {Py.Repr(one.Responses)}");
        Ensure(one.UnprocessedKeys is not { Count: > 0 }, $"unexpected unprocessed keys {Py.Repr(one.UnprocessedKeys)}");

        // 100 entries passes the size bound and then fails on the first table that does not exist.
        var missing = Enumerable.Range(0, 100).Select(i => $"{table}-gone{i:000}").ToList();
        var got = await Rejected(() => ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(table, missing[..99]) }));
        var expected = ("ResourceNotFoundException", "Requested resource not found");
        Ensure(got == expected, $"100 tables: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        got = await Rejected(() => ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(table, missing) }));
        expected = (
            "ValidationException",
            "1 validation error detected: Value at 'RequestItems' failed to satisfy constraint: " +
            "Member must have length less than or equal to 100");
        Ensure(got == expected, $"101 tables: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        got = await Rejected(() => ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = [] }));
        expected = (
            "ValidationException",
            "1 validation error detected: Value at 'RequestItems' failed to satisfy constraint: " +
            "Member must have length greater than or equal to 1");
        Ensure(got == expected, $"empty map: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        var again = await ddb.BatchGetItemAsync(new BatchGetItemRequest { RequestItems = Request(table, []) });
        Ensure(Py.Equal(again.Responses, Want()), $"after the refusals the one-table batch returned {Py.Repr(again.Responses)}");
    }

    private static async Task<(string? Code, string? Message)> Rejected(Func<Task<BatchGetItemResponse>> call) =>
        (await Refusal(call, outcome => $"the request was accepted but should have been refused: {outcome}")).CodeAndMessage();

    /// <summary>One key against the real table plus one key against each never-created table name.</summary>
    private static Dictionary<string, KeysAndAttributes> Request(string own, IEnumerable<string> absentNames)
    {
        var items = new Dictionary<string, KeysAndAttributes>(StringComparer.Ordinal)
        {
            [own] = new KeysAndAttributes { Keys = [Item(("id", S("crate-3")))], ConsistentRead = true },
        };
        foreach (var name in absentNames)
        {
            items[name] = new KeysAndAttributes { Keys = [Item(("id", S("nothing")))] };
        }

        return items;
    }
}
