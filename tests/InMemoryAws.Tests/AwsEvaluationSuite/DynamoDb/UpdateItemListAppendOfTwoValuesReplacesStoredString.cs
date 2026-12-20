// Translated from behavioral/dynamodb/check_update_item_list_append_of_two_values_replaces_stored_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-of-two-values-replaces-stored-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOfTwoValuesReplacesStoredString
{
    private const string Check = "update-item-list-append-of-two-values-replaces-stored-string";

    /// <summary>
    /// list_append over two value operands builds their concatenation in operand order, replacing a
    /// stored String and creating an absent attribute, with no document path in either operand.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-of-two-values-replaces-stored-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-twovals-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        double PollBudget() => Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        ctx.OnCleanup(() => DropTableWithin(ddb, table, PollBudget())());
        await ddb.UntilActive(table, PollBudget(), status => $"table {Py.Repr(table)} stayed {Py.Repr(status)}", intervalSeconds: 1.0);

        var key = Item(("pk", S("ticket-3")));
        await ddb.PutItemAsync(table, Item(("pk", S("ticket-3")), ("label", S("draft")), ("hits", N("4"))));
        var head = L(S("red"), N("12"));
        var tail = L(Bool(false));

        var answer = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = list_append(:head, :tail), extra = list_append(:tail, :head)",
            ExpressionAttributeValues = Item((":head", head), (":tail", tail)),
            ReturnValues = ReturnValue.UPDATED_OLD,
        });
        Ensure(
            Py.Equal(answer.Attributes, Item(("label", S("draft")))),
            $"UPDATED_OLD should hold only the String label replaced; it was {Py.Repr(answer.Attributes)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        var wantLabel = L(S("red"), N("12"), Bool(false));
        var wantExtra = L(Bool(false), S("red"), N("12"));
        Ensure(Py.Equal(item["label"], wantLabel), $"label became {Py.Repr(item["label"])}, not {Py.Repr(wantLabel)}");
        Ensure(Py.Equal(item["extra"], wantExtra), $"extra became {Py.Repr(item["extra"])}, not {Py.Repr(wantExtra)}");
        Ensure(
            Py.Equal(item, Item(("pk", S("ticket-3")), ("hits", N("4")), ("label", wantLabel), ("extra", wantExtra))),
            $"the update touched an attribute it did not name; the item reads {Py.Repr(item)}");
    }
}
