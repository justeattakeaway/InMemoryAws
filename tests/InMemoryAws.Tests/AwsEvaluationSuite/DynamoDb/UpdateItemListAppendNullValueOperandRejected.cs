// Translated from behavioral/dynamodb/check_update_item_list_append_null_value_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-null-value-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendNullValueOperandRejected
{
    private const string Check = "update-item-list-append-null-value-operand-rejected";

    /// <summary>
    /// A NULL value is no List to list_append: appending it to a list nested in a map is refused
    /// and the map keeps its list, while a List holding a NULL element appends at that path.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-null-value-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lanu-");
        await ddb.CreateKeyedTable(table, "order_id", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("order_id", S("o-100")));
        var shipping = M(("events", L(S("packed"))), ("carrier", S("ground")));
        await ddb.PutItemAsync(table, Item(("order_id", S("o-100")), ("shipping", shipping)));
        var names = Names(("#s", "shipping"), ("#e", "events"));
        var operand = "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: list_append, operand type: NULL";

        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #s.#e = list_append(#s.#e, :gap)",
                ExpressionAttributeNames = names,
                ExpressionAttributeValues = Item((":gap", Null())),
            }),
            reply => $"the update was accepted with {reply}; a refusal was expected");
        Ensure(Py.Equal(got, ("ValidationException", operand)), $"list_append(shipping.events, :gap) with a NULL value answered {Py.Repr(got)}");
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, Item(("order_id", S("o-100")), ("shipping", shipping))), $"the refused nested append changed the item: {Py.Repr(item)}");

        var appended = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #s.#e = list_append(#s.#e, :gap)",
            ExpressionAttributeNames = names,
            ExpressionAttributeValues = Item((":gap", L(Null()))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var wantEvents = L(S("packed"), Null());
        Ensure(
            Py.Equal(appended.Attributes, Item(("shipping", M(("events", wantEvents))))),
            $"appending a List holding NULL returned {Py.Repr(appended.Attributes)}");
        item = await ddb.ConsistentItem(table, key);
        var wantItem = Item(("order_id", S("o-100")), ("shipping", M(("events", wantEvents), ("carrier", S("ground")))));
        Ensure(Py.Equal(item, wantItem), $"after the List append the item should be {Py.Repr(wantItem)}: {Py.Repr(item)}");
    }
}
