// Translated from behavioral/dynamodb/check_update_item_list_append_into_nested_list_element_refused_on_string_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-into-nested-list-element-refused-on-string-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendIntoNestedListElementRefusedOnStringElement
{
    private const string Check = "update-item-list-append-into-nested-list-element-refused-on-string-element";

    /// <summary>
    /// list_append on a list-index path appends inside a nested List element, but the same call on
    /// an element holding a String is refused as a wrong operand type and the item is left as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-into-nested-list-element-refused-on-string-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nestidx-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        double WaitS() => Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        ctx.OnCleanup(() => DropTableWithin(ddb, table, WaitS())());
        await ddb.UntilActive(table, WaitS(), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when its wait ran out", intervalSeconds: 1.0);

        var key = Item(("pk", S("rack-7")));
        await ddb.PutItemAsync(table, Item(("pk", S("rack-7")), ("rows", L(L(S("north")), S("loose")))));
        var extra = Item((":extra", L(S("south"))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #r[0] = list_append(#r[0], :extra)",
            ExpressionAttributeNames = Names(("#r", "rows")),
            ExpressionAttributeValues = extra,
        });
        var grown = L(L(S("north"), S("south")), S("loose"));
        var afterControl = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterControl["rows"], grown),
            $"appending into the nested list at rows[0] left rows as {Py.Repr(afterControl["rows"])}");

        var (code, message) = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #r[1] = list_append(#r[1], :extra)",
                ExpressionAttributeNames = Names(("#r", "rows")),
                ExpressionAttributeValues = extra,
            }),
            answer => $"the update was expected to be refused but was applied: {answer}");
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"list_append on the String element rows[1] answered {Py.Repr(code)}: {Py.Repr(message)}");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(final, Item(("pk", S("rack-7")), ("rows", grown))), $"the refused append changed the item; it now reads {Py.Repr(final)}");
    }
}
