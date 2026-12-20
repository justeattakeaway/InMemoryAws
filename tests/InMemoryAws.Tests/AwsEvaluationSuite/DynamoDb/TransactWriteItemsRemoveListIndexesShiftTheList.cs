// Translated from behavioral/dynamodb/check_transact_write_items_remove_list_indexes_shift_the_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-remove-list-indexes-shift-the-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsRemoveListIndexesShiftTheList
{
    private const string Check = "transact-write-items-remove-list-indexes-shift-the-list";

    /// <summary>
    /// REMOVE of list indexes inside a TransactWriteItems Update resolves each index against the
    /// list as stored, then closes the gaps; an index past the end removes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-remove-list-indexes-shift-the-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-txrm-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.UntilActive(
            table, Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0)), state => $"table remained {Py.Repr(state)} at its deadline");

        var route = Item(("pk", S("route")));
        var queue = Item(("pk", S("queue")));
        await ddb.PutItemAsync(table, Item(("pk", S("route")), ("stops", L([.. new[] { "depot", "mill", "quay", "yard", "gate" }.Select(S)]))));
        await ddb.PutItemAsync(table, Item(("pk", S("queue")), ("jobs", L([.. new[] { "first", "second", "third" }.Select(S)]))));

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Update = new Update { TableName = table, Key = route, UpdateExpression = "REMOVE stops[1], stops[3]" } },
                new TransactWriteItem
                {
                    Update = new Update
                    {
                        TableName = table,
                        Key = queue,
                        UpdateExpression = "REMOVE #j[0] SET done = :one",
                        ExpressionAttributeNames = Names(("#j", "jobs")),
                        ExpressionAttributeValues = Item((":one", N("1"))),
                    },
                },
            ],
        });
        var stops = Strings((await ddb.ConsistentItem(table, route))!["stops"]);
        Ensure(
            stops.SequenceEqual(["depot", "quay", "gate"]),
            $"REMOVE stops[1], stops[3] left {Py.Repr(stops)}, expected ['depot', 'quay', 'gate']");
        var moved = (await ddb.ConsistentItem(table, queue))!;
        Ensure(
            Strings(moved["jobs"]).SequenceEqual(["second", "third"]) && Py.Equal(moved["done"], N("1")),
            $"REMOVE #j[0] SET done = :one left {Py.Repr(moved)}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Update = new Update { TableName = table, Key = route, UpdateExpression = "REMOVE stops[7]" } },
                new TransactWriteItem { Update = new Update { TableName = table, Key = queue, UpdateExpression = "REMOVE jobs[1]" } },
            ],
        });
        var beyond = Strings((await ddb.ConsistentItem(table, route))!["stops"]);
        Ensure(beyond.SequenceEqual(["depot", "quay", "gate"]), $"REMOVE stops[7] on a three-element list changed it to {Py.Repr(beyond)}");
        var last = Strings((await ddb.ConsistentItem(table, queue))!["jobs"]);
        Ensure(last.SequenceEqual(["second"]), $"REMOVE jobs[1] in the same transaction left {Py.Repr(last)}");
    }

    /// <summary>The S members of a List attribute, in order; fails on any other shape.</summary>
    private static List<string> Strings(AttributeValue attr)
    {
        Ensure(attr.L is not null, $"expected a list, got {Py.Repr(attr)}");
        var output = new List<string>();
        foreach (var element in attr.L!)
        {
            Ensure(element.S is not null, $"expected a string element, got {Py.Repr(element)}");
            output.Add(element.S!);
        }

        return output;
    }
}
