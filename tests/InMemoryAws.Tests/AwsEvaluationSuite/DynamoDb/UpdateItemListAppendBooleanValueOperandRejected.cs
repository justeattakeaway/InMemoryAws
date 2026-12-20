// Translated from behavioral/dynamodb/check_update_item_list_append_boolean_value_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-boolean-value-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendBooleanValueOperandRejected
{
    private const string Check = "update-item-list-append-boolean-value-operand-rejected";

    /// <summary>
    /// A Boolean value given to list_append is refused, alone or beside a valid SET action, and
    /// nothing in that request is written; a one-element List holding the Boolean appends.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-boolean-value-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-labo-");
        await ddb.CreateKeyedTable(table, "device", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("device", S("switch-a")));
        await ddb.PutItemAsync(table, Item(("device", S("switch-a")), ("toggles", L(Bool(false)))));
        var operand = "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: list_append, operand type: BOOL";

        var wrapped = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET toggles = list_append(toggles, :on)",
            ExpressionAttributeValues = Item((":on", L(Bool(true)))),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        var afterControl = Item(("device", S("switch-a")), ("toggles", L(Bool(false), Bool(true))));
        Ensure(Py.Equal(wrapped.Attributes, afterControl), $"appending a List holding true returned {Py.Repr(wrapped.Attributes)}");

        static string Accepted(string reply) => $"expected a refusal, the update returned {reply}";
        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET toggles = list_append(toggles, :on)",
                ExpressionAttributeValues = Item((":on", Bool(true))),
            }),
            Accepted);
        Ensure(Py.Equal(got, ("ValidationException", operand)), $"list_append(toggles, :on) with a bare Boolean answered {Py.Repr(got)}");

        got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET label = :name, toggles = list_append(:on, toggles)",
                ExpressionAttributeValues = Item((":on", Bool(true)), (":name", S("hallway"))),
            }),
            Accepted);
        Ensure(Py.Equal(got, ("ValidationException", operand)), $"a SET with a valid action and a Boolean list_append operand answered {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, afterControl), $"after two refused updates the item should be {Py.Repr(afterControl)}, read {Py.Repr(item)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = :name",
            ExpressionAttributeValues = Item((":name", S("hallway"))),
        });
        item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, new Dictionary<string, AttributeValue>(afterControl) { ["label"] = S("hallway") }),
            $"the valid SET alone should write label, read {Py.Repr(item)}");
    }
}
