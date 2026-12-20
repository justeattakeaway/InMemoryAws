// Translated from behavioral/dynamodb/check_transact_update_add_onto_stored_map_cancels_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-update-add-onto-stored-map-cancels-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactUpdateAddOntoStoredMapCancelsRejected
{
    private const string Check = "transact-update-add-onto-stored-map-cancels-rejected";
    private const string BadOperand = "An operand in the update expression has an incorrect data type";

    private static readonly (string?, string?) Cancelled = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[None, ValidationError]");

    /// <summary>
    /// A TransactWriteItems Update whose ADD meets a stored Map cancels with a ValidationError
    /// reason and applies no member, while ADD onto a stored Number in the same shape commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-update-add-onto-stored-map-cancels-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txmap-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 40.0), status => $"table stayed {Py.Repr(status)} past the wait");

        var key = Item(("id", S("profile")));
        var stored = Item(("id", S("profile")), ("settings", M(("theme", S("dark")))), ("visits", N("4")));
        await ddb.PutItemAsync(table, stored);
        var auditKey = Item(("id", S("audit")));

        TransactWriteItemsRequest Members(string target) => new()
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("id", S("audit")), ("seen", Bool(true))) } },
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = key,
                        UpdateExpression = "ADD #t :inc",
                        ExpressionAttributeNames = Names(("#t", target)),
                        ExpressionAttributeValues = Item((":inc", N("3"))),
                    },
                },
            ],
        };

        var resp = await Refusal(
            () => ddb.TransactWriteItemsAsync(Members("settings")),
            result => $"the transaction was expected to be cancelled but committed: {result}");
        var got = resp.CodeAndMessage();
        Ensure(got == Cancelled, $"ADD onto a stored map answered {Py.Repr(got)}, expected {Py.Repr(Cancelled)}");
        var reasons = resp.BotoReasons();
        Ensure(
            Py.Equal(reasons, new List<Dictionary<string, object?>> { Reason("None"), Reason("ValidationError", BadOperand) }),
            $"cancellation reasons were {Py.Repr(reasons)}");
        var audit = await ddb.ConsistentItem(table, auditKey);
        Ensure(audit is null, $"the cancelled transaction wrote its Put: {Py.Repr(audit)}");
        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, stored), $"the cancelled transaction changed the item to {Py.Repr(held)}");

        await ddb.TransactWriteItemsAsync(Members("visits"));
        audit = await ddb.ConsistentItem(table, auditKey);
        Ensure(Py.Equal(audit, Item(("id", S("audit")), ("seen", Bool(true)))), $"the committed Put read back as {Py.Repr(audit)}");
        var done = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(done, Item(("id", S("profile")), ("settings", M(("theme", S("dark")))), ("visits", N("7")))),
            $"ADD 3 onto 4 left the item as {Py.Repr(done)}");
    }
}
