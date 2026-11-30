// Translated from behavioral/dynamodb/check_execute_transaction_empty_statement_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-empty-statement-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionEmptyStatementListRejected
{
    private const string Check = "execute-transaction-empty-statement-list-rejected";

    /// <summary>
    /// ExecuteTransaction with an empty TransactStatements list is refused by the service with a
    /// length validation error, while a one-statement transaction (the lower bound) commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-empty-statement-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK refuses an empty list locally; the service's own answer is what is graded. (The
        // .NET SDK doesn't validate client-side.)
        var table = FidelityContext.UniqueName("sim2real-etxe-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, 180, _ => "table not ACTIVE after 180s");

        var insert = $"INSERT INTO \"{table}\" VALUE {{'sku': ?, 'bin': ?}}";
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements = [new ParameterizedStatement { Statement = insert, Parameters = [S("widget-1"), N("12")] }],
        });
        var got = await ddb.ConsistentItem(table, Item(("sku", S("widget-1"))));
        Ensure(
            Py.Equal(got, Item(("sku", S("widget-1")), ("bin", N("12")))),
            $"a single-statement transaction should have inserted the item; read {Py.Repr(got)}");

        var (code, msg) = (await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = [] }),
            outcome => $"the request was accepted but should have been refused: {outcome}")).CodeAndMessage();
        var expected = (
            "ValidationException",
            "1 validation error detected: Value '[]' at 'transactStatements' failed to satisfy " +
            "constraint: Member must have length greater than or equal to 1");
        Ensure((code, msg) == expected, $"expected {Py.Repr(expected)}, got {Py.Repr((code, msg))}");

        var keys = await ItemKeys(ddb, table);
        Ensure(keys.SequenceEqual(["widget-1"]), $"the table should still hold only the committed item; holds {Py.Repr(keys)}");
    }

    /// <summary>Every partition key value in the table, read with strong consistency.</summary>
    private static async Task<List<string>> ItemKeys(IAmazonDynamoDB ddb, string table)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            keys.UnionWith(page.Items.Select(i => i["sku"].S));
            start = page.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (start is not null);

        return Sorted(keys);
    }
}
