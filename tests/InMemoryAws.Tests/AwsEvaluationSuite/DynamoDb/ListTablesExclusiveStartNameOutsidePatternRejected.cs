// Translated from behavioral/dynamodb/check_list_tables_exclusive_start_name_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-tables-exclusive-start-name-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListTablesExclusiveStartNameOutsidePatternRejected
{
    private const string Check = "list-tables-exclusive-start-name-outside-pattern-rejected";

    /// <summary>
    /// ListTables refuses an ExclusiveStartTableName holding '#', while the same name with '-'
    /// is accepted, and paging from the check's own table name never returns that table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-tables-exclusive-start-name-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ltstart-");

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("k", ScalarAttributeType.S)],
            KeySchema = [new("k", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 100));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var bad = $"{table}#a";
        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.ListTablesAsync(new ListTablesRequest { ExclusiveStartTableName = bad }),
            answer => $"ListTables was expected to be refused but was accepted: {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{bad}' at 'exclusiveStartTableName' failed to "
            + "satisfy constraint: Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+");
        Ensure(got == want, $"a start name holding '#' gave {Py.Repr(got)}");

        var neighbour = $"{table}-a";
        var afterNeighbour = await TableInventory.ListAll(ddb, neighbour);
        Ensure(!afterNeighbour.Contains(table), "paging after a name that sorts after the table still returned the table");

        var everything = await TableInventory.ListAll(ddb);
        Ensure(everything.Contains(table), "the table is missing from an unstarted ListTables listing");

        var afterOwn = await TableInventory.ListAll(ddb, table);
        Ensure(!afterOwn.Contains(table), "paging after the table's own name returned the table itself");

        var beforeOwn = await TableInventory.ListAll(ddb, table[..^1]);
        Ensure(beforeOwn.Contains(table), "paging after a prefix of the table's name did not reach the table");
    }
}
