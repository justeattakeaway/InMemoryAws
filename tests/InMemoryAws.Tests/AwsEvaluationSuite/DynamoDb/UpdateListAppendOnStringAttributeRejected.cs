// Translated from behavioral/dynamodb/check_update_list_append_on_string_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-on-string-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendOnStringAttributeRejected
{
    private const string Check = "update-list-append-on-string-attribute-rejected";

    /// <summary>
    /// list_append whose path operand holds a String is refused at update time, in either operand
    /// order, and leaves the item as it was; once that attribute holds a List the same update appends.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-on-string-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-la-str-");
        await ddb.CreateKeyedTable(table, "id", Check);

        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: WaitBudgetAttempts(ctx))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: WaitBudgetAttempts(ctx));

        var key = Item(("id", S("note-7")));
        var stored = Item(("id", S("note-7")), ("label", S("draft")), ("events", L(S("opened"))));
        await ddb.PutItemAsync(table, new Dictionary<string, AttributeValue>(stored));
        var extra = Item((":more", L(S("edited"))));

        // Legal neighbour: the same function on the attribute that holds a List.
        var ok = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET events = list_append(events, :more)",
            ExpressionAttributeValues = extra,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var grown = L(S("opened"), S("edited"));
        Ensure(
            Py.Equal(ok.Attributes, Item(("events", grown))),
            $"list_append on a List attribute returned {Py.Repr(ok.Attributes)}, expected events={Py.Repr(grown)}");
        stored["events"] = grown;

        var expected = ("ValidationException", RuntimeTypeError);
        foreach (var expression in new[] { "SET label = list_append(label, :more)", "SET label = list_append(:more, label)" })
        {
            var got = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = extra,
                }),
                answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, expected),
                $"{Py.Repr(expression)} on a String attribute answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        }

        // A String value operand is refused by the expression parser, before the item is read.
        var parsed = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET events = list_append(events, :word)",
                ExpressionAttributeValues = Item((":word", S("edited"))),
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        const string parseMessage = "1 validation error detected: Invalid UpdateExpression: Incorrect operand " +
            "type for operator or function; operator or function: list_append, " +
            "operand type: S";
        Ensure(
            Py.Equal(parsed, ("ValidationException", parseMessage)),
            $"list_append with a String value operand answered {Py.Repr(parsed)}, expected " +
            $"{Py.Repr(("ValidationException", parseMessage))}");

        var after = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(after, stored), $"refused updates changed the item: read {Py.Repr(after)}, expected {Py.Repr(stored)}");

        // Restore: give the attribute a List, then the refused update succeeds unchanged.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = :start",
            ExpressionAttributeValues = Item((":start", L(S("draft")))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET label = list_append(label, :more)",
            ExpressionAttributeValues = extra,
        });
        var final = (await ddb.ConsistentItem(table, key))!;
        var want = L(S("draft"), S("edited"));
        Ensure(
            Py.Equal(final.GetValueOrDefault("label"), want),
            $"after label became a List, list_append left it {Py.Repr(final.GetValueOrDefault("label"))}, expected {Py.Repr(want)}");
        Ensure(
            Py.Equal(final.GetValueOrDefault("events"), grown),
            $"events changed to {Py.Repr(final.GetValueOrDefault("events"))} by updates that did not name it; " +
            $"expected {Py.Repr(grown)}");
    }

    private const string RuntimeTypeError = "An operand in the update expression has an incorrect data type";

    /// <summary>The check's <c>_wait_budget</c>: waiter attempts at a 2 s delay that fit in the time left.</summary>
    private static int WaitBudgetAttempts(FidelityContext ctx, double floorSeconds = 30.0) =>
        Math.Max((int)(floorSeconds / 2), (int)((ctx.TimeLeftSeconds - 30.0) / 2));
}
