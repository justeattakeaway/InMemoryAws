// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_whole_list_fails_while_its_element_matches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-whole-list-fails-while-its-element-matches</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithWholeListFailsWhileItsElementMatches
{
    private const string Check = "update-item-condition-begins-with-whole-list-fails-while-its-element-matches";

    /// <summary>
    /// begins_with on a List path is false although its first element has the prefix; on the
    /// element's index path it holds, and on another element without the prefix it is false again.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-whole-list-fails-while-its-element-matches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwlist-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("job-3")));
        var steps = L(S("boot-a"), S("run"));
        await ddb.PutItemAsync(table, Item(("id", S("job-3")), ("steps", steps), ("marks", N("0"))));

        Task<UpdateItemResponse> MarkIf(string path) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #m = #m + :one",
            ConditionExpression = $"begins_with({path}, :pre)",
            ExpressionAttributeNames = Names(("#m", "marks"), ("#s", "steps")),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S("boot"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<AttributeValue> Marks() => (await ddb.ConsistentItem(table, key))!["marks"];

        static string Accepted(string reply) => $"the update was accepted with {reply}";

        var got = await RefusedWith(() => MarkIf("#s"), Accepted);
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with on the whole List answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
        var marks = await Marks();
        Ensure(Py.Equal(marks, N("0")), $"the refused update moved marks to {Py.Repr(marks)}");

        var held = await MarkIf("#s[0]");
        Ensure(
            Py.Equal(held.Attributes, Item(("marks", N("1")))),
            $"begins_with(steps[0], 'boot') on 'boot-a' returned {Py.Repr(held.Attributes)}");

        got = await RefusedWith(() => MarkIf("#s[1]"), Accepted);
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with(steps[1], 'boot') on 'run' answered {Py.Repr(got)}");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, Item(("id", S("job-3")), ("steps", steps), ("marks", N("1")))),
            $"after two refused updates and one applied the item reads {Py.Repr(item)}");
    }
}
