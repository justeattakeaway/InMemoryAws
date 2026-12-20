// Translated from behavioral/dynamodb/check_update_item_list_append_of_a_list_with_itself_doubles_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-of-a-list-with-itself-doubles-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOfAListWithItselfDoublesIt
{
    private const string Check = "update-item-list-append-of-a-list-with-itself-doubles-it";

    /// <summary>
    /// list_append may name one stored List as both operands, and each such update makes the
    /// List its own contents twice over.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-of-a-list-with-itself-doubles-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-selfapp-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        double PollBudget() => Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        ctx.OnCleanup(() => DropTableWithin(ddb, table, PollBudget())());
        await ddb.UntilActive(table, PollBudget(), _ => $"{Py.Repr(table)} did not become ACTIVE", intervalSeconds: 1.0);

        var key = Item(("pk", S("loop-2")));
        AttributeValue[] beat = [S("tick"), N("1")];
        await ddb.PutItemAsync(table, Item(("pk", S("loop-2")), ("beat", L(beat))));

        var once = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET beat = list_append(beat, beat)",
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(once, Item(("beat", L([.. beat, .. beat])))), $"one self-append returned {Py.Repr(once)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET beat = list_append(beat, beat)",
        });
        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, Item(("pk", S("loop-2")), ("beat", L([.. beat, .. beat, .. beat, .. beat])))),
            $"two self-appends should leave four copies of the original pair; the item is {Py.Repr(item)}");
    }
}
