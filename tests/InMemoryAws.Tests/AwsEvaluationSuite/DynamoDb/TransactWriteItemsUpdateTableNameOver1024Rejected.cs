// Translated from behavioral/dynamodb/check_transact_write_items_update_table_name_over_1024_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-update-table-name-over-1024-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsUpdateTableNameOver1024Rejected
{
    private const string Check = "transact-write-items-update-table-name-over-1024-rejected";

    private static List<TransactWriteItem> Bump(string table) =>
    [
        new TransactWriteItem
        {
            Update = new Update
            {
                TableName = table,
                Key = Item(("id", S("acct"))),
                UpdateExpression = "SET tally = tally + :one",
                ExpressionAttributeValues = Item((":one", N("1"))),
            },
        },
    ];

    private static async Task<string> Tally(IAmazonDynamoDB ddb, string table)
    {
        var got = await ddb.ConsistentItem(table, Item(("id", S("acct"))));
        Ensure(got is { Count: > 0 }, $"the acct item vanished from {table}: {Py.Repr(got)}");
        return got["tally"].N;
    }

    /// <summary>
    /// A TransactWriteItems Update whose TableName is 1025 characters is refused on the length
    /// bound before any lookup and applies nothing; the same update on the real table applies once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-update-table-name-over-1024-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txname-");

        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("id", S("acct")), ("tally", N("7"))) });

        var longName = new string('q', 1025);
        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Bump(longName) }),
            answer => $"the call was expected to be refused but succeeded: {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value at "
            + "'TransactItems.0.member.Update.TableName' failed to satisfy constraint: "
            + "Member must have length less than or equal to 1024");
        Ensure(got.Code == want.Item1 && got == want,
            $"1025-character TableName: expected {Py.Repr(want.Item1)} with the length message, "
            + $"got {Py.Repr(got.Code)}: {Py.Repr(got.Message?[..Math.Min(300, got.Message.Length)])}");
        Ensure(await Tally(ddb, table) == "7", "the refused transaction changed the tally");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Bump(table) });
        var tally = await Tally(ddb, table);
        Ensure(tally == "8", $"the transaction on the real table left tally {Py.Repr(tally)}, expected '8'");
    }
}
