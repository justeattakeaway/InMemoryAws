// Translated from behavioral/dynamodb/check_execute_transaction_write_naming_absent_table_cancels_sibling_insert_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-write-naming-absent-table-cancels-sibling-insert-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionWriteNamingAbsentTableCancelsSiblingInsertRejected
{
    private const string Check = "execute-transaction-write-naming-absent-table-cancels-sibling-insert-rejected";

    private static readonly (string?, string?) ExpectedCancel = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[None, ResourceNotFound]");

    private static readonly List<Dictionary<string, object?>> ExpectedReasons =
    [
        Reason("None"),
        Reason("ResourceNotFound", "Requested resource not found"),
    ];

    /// <summary>
    /// A PartiQL write transaction whose UPDATE names a table that does not exist is cancelled with
    /// a ResourceNotFound reason in that statement's slot, and its INSERT into a live table is not kept.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-write-naming-absent-table-cancels-sibling-insert-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var live = FidelityContext.UniqueName("sim2real-txabs-");
        var neverCreated = FidelityContext.UniqueName("sim2real-txabs-none-");

        await ddb.CreateKeyedTable(live, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, live, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(live, delaySeconds: 2, maxAttempts: 90);

        // Positive control: the same INSERT shape commits on its own.
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = [Insert(live, "control")] });
        var control = await Stored(ddb, live, "control");
        Ensure(
            Py.Equal(control, Item(("pk", S("control")), ("note", S("written-control")))),
            $"the control transaction's item read back as {Py.Repr(control)}");

        var ghostUpdate = new ParameterizedStatement
        {
            Statement = $"UPDATE \"{neverCreated}\" SET note = ? WHERE pk = ?",
            Parameters = [S("unreachable"), S("sibling")],
        };
        var response = await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = [Insert(live, "sibling"), ghostUpdate] }),
            answer => $"the transaction was expected to be refused, but it committed: {answer}");
        var got = response.CodeAndMessage();
        Ensure(got == ExpectedCancel, $"the transaction naming an absent table was refused with {Py.Repr(got)}");
        var reasons = response.BotoReasons();
        Ensure(
            Py.Equal(reasons, ExpectedReasons),
            $"CancellationReasons were {Py.Repr(reasons)}, expected {Py.Repr(ExpectedReasons)}");

        var sibling = await Stored(ddb, live, "sibling");
        Ensure(sibling is null, $"the cancelled transaction's INSERT was kept: {Py.Repr(sibling)}");

        // Restore: without the statement on the absent table, the identical INSERT commits.
        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest { TransactStatements = [Insert(live, "sibling")] });
        sibling = await Stored(ddb, live, "sibling");
        Ensure(
            Py.Equal(sibling, Item(("pk", S("sibling")), ("note", S("written-sibling")))),
            $"the INSERT alone read back as {Py.Repr(sibling)}");
    }

    private static ParameterizedStatement Insert(string table, string pk) => new()
    {
        Statement = $"INSERT INTO \"{table}\" VALUE {{'pk': ?, 'note': ?}}",
        Parameters = [S(pk), S($"written-{pk}")],
    };

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));
}
