// Translated from behavioral/dynamodb/check_update_remove_list_index_of_string_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-remove-list-index-of-string-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRemoveListIndexOfStringAttributeRejected
{
    private const string Check = "update-remove-list-index-of-string-attribute-rejected";

    private const string InvalidPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE path[0] needs a list at path: on a String attribute it is a ValidationException that
    /// applies no action, while REMOVE of index 0 of a List attribute drops it and shifts the rest down.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-remove-list-index-of-string-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rmidx-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 45.0),
            status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("id", S("queue")));
        var original = Item(
            ("id", S("queue")),
            ("title", S("abc")),
            ("steps", L(S("first"), S("second"), S("third"))));
        await ddb.PutItemAsync(table, original);

        // The refused expression also removes a list element: that action may not land either.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE title[0], steps[0]",
            }),
            answer => $"the update was expected to be refused but was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", InvalidPath)),
            $"REMOVE of a list index on a String attribute answered {Py.Repr((code, message))}");
        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unchanged, original),
            $"the refused update must leave the item exactly as written, got {Py.Repr(unchanged)}");

        // Legal neighbour: the same index on the List attribute is removed and the tail shifts down.
        var output = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE steps[0]",
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        // UPDATED_NEW projects the updated path steps[0] onto the new item: the shifted-in element.
        Ensure(
            Py.Equal(output.Attributes, Item(("steps", L(S("second"))))),
            $"UPDATED_NEW after REMOVE steps[0] was {Py.Repr(output.Attributes)}, expected steps[0] of the new item");
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(after["steps"], L(S("second"), S("third"))), $"stored steps are {Py.Repr(after["steps"])}");
        Ensure(Py.Equal(after["title"], S("abc")), $"the String attribute changed to {Py.Repr(after["title"])}");
    }
}
