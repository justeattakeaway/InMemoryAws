// Translated from behavioral/dynamodb/check_transact_update_remove_list_index_on_stored_null_cancels_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-update-remove-list-index-on-stored-null-cancels-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactUpdateRemoveListIndexOnStoredNullCancelsRejected
{
    private const string Check = "transact-update-remove-list-index-on-stored-null-cancels-rejected";
    private const string BadPath = "The document path provided in the update expression is invalid for update";

    private static readonly (string?, string?) Cancelled = (
        "TransactionCanceledException",
        "Transaction cancelled, please refer cancellation reasons for specific reasons " +
        "[None, ValidationError]");

    /// <summary>
    /// A TransactWriteItems Update with REMOVE x[0] where x holds NULL cancels with a ValidationError
    /// reason and the sibling Delete is not applied; REMOVE of index 0 on a stored List commits.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-update-remove-list-index-on-stored-null-cancels-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txnull-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 40.0), _ => "the table never reached ACTIVE");

        var key = Item(("k", S("queue")));
        var stored = Item(("k", S("queue")), ("parked", Null()), ("jobs", L(S("build"), S("test"), S("ship"))));
        await ddb.PutItemAsync(table, stored);
        var staleKey = Item(("k", S("stale")));
        var stale = Item(("k", S("stale")), ("note", S("to be deleted")));
        await ddb.PutItemAsync(table, stale);

        TransactWriteItemsRequest Members(string path) => new()
        {
            TransactItems =
            [
                new TransactWriteItem { Delete = new Delete { TableName = table, Key = staleKey } },
                new TransactWriteItem { Update = new Update { TableName = table, Key = key, UpdateExpression = $"REMOVE {path}[0]" } },
            ],
        };

        var resp = await Refusal(
            () => ddb.TransactWriteItemsAsync(Members("parked")),
            output => $"REMOVE of an index on a NULL attribute committed: {output}");
        var got = resp.CodeAndMessage();
        Ensure(got == Cancelled, $"REMOVE parked[0] answered {Py.Repr(got)}, expected {Py.Repr(Cancelled)}");
        var reasons = resp.BotoReasons();
        Ensure(
            Py.Equal(reasons, new List<Dictionary<string, object?>> { Reason("None"), Reason("ValidationError", BadPath) }),
            $"cancellation reasons were {Py.Repr(reasons)}");
        var kept = await ddb.ConsistentItem(table, staleKey);
        Ensure(Py.Equal(kept, stale), $"the cancelled transaction applied its Delete: the item reads {Py.Repr(kept)}");
        var same = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(same, stored), $"the cancelled transaction changed the item to {Py.Repr(same)}");

        await ddb.TransactWriteItemsAsync(Members("jobs"));
        var gone = await ddb.ConsistentItem(table, staleKey);
        Ensure(gone is null, $"the committed Delete left {Py.Repr(gone)}");
        var after = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(after, Item(("k", S("queue")), ("parked", Null()), ("jobs", L(S("test"), S("ship"))))),
            $"REMOVE jobs[0] left the item as {Py.Repr(after)}");
    }
}
