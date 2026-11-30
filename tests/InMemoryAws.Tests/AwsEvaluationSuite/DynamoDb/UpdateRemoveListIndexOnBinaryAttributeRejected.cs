// Translated from behavioral/dynamodb/check_update_remove_list_index_on_binary_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-remove-list-index-on-binary-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRemoveListIndexOnBinaryAttributeRejected
{
    private const string Check = "update-remove-list-index-on-binary-attribute-rejected";

    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE with a list index is refused when the attribute holds Binary, leaving it intact,
    /// while the same REMOVE on a List shifts its elements and a plain REMOVE drops the Binary.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-remove-list-index-on-binary-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-rmbin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("row-1")));
        byte[] raw = [0x00, 0x7F, 0x80, 0xFF];
        await ddb.PutItemAsync(table, Item(
            ("id", S("row-1")),
            ("chunk", B(raw)),
            ("queue", L(S("first"), S("second"), S("third")))));
        var names = Names(("#c", "chunk"), ("#q", "queue"));

        // Legal neighbour: the same REMOVE-by-index on a List attribute.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE #q[0]",
            ExpressionAttributeNames = Names(("#q", "queue")),
        });
        var afterList = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterList["queue"], L(S("second"), S("third"))),
            $"REMOVE queue[0] on a 3-element list left {Py.Repr(afterList["queue"])}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE #c[0]",
                ExpressionAttributeNames = Names(("#c", "chunk")),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", BadPath)),
            $"REMOVE chunk[0] on a Binary attribute answered {Py.Repr(code)} {Py.Repr(message)}");

        // A refused index on one attribute fails the whole expression, list action included.
        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE #q[0], #c[1]",
                ExpressionAttributeNames = names,
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", BadPath)),
            $"REMOVE queue[0], chunk[1] answered {Py.Repr(code)} {Py.Repr(message)}");

        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(held["chunk"], B(raw)), $"the refused REMOVEs changed chunk to {Py.Repr(held["chunk"])}");
        Ensure(
            Py.Equal(held["queue"], L(S("second"), S("third"))),
            $"the refused two-action REMOVE still changed queue to {Py.Repr(held["queue"])}");

        // Without the index the Binary attribute is removable.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE #c",
            ExpressionAttributeNames = Names(("#c", "chunk")),
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        var keys = Sorted(final.Keys);
        Ensure(Py.Equal(keys, new[] { "id", "queue" }), $"after REMOVE chunk the item holds {Py.Repr(keys)}");
    }
}
