// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_a_present_list_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-a-present-list-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnAPresentListRejected
{
    private const string Check = "update-item-attribute-not-exists-on-a-present-list-rejected";

    /// <summary>
    /// attribute_not_exists on a list attribute, or on an index inside it, refuses the update;
    /// on the index one past the end it holds, so a guarded SET appends exactly once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-a-present-list-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-listnotexists-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("queue-3")));
        AttributeValue[] steps = [S("draft"), S("review")];
        await ddb.PutItemAsync(table, Item(("id", S("queue-3")), ("steps", L(steps))));

        Task<UpdateItemResponse> GuardedSet(int index, string value, string guard) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = $"SET #steps[{index}] = :v",
            ConditionExpression = $"attribute_not_exists({guard})",
            ExpressionAttributeNames = Names(("#steps", "steps")),
            ExpressionAttributeValues = Item((":v", S(value))),
        });

        await Refused(() => GuardedSet(2, "publish", "#steps"), "attribute_not_exists on the present list attribute");
        await Refused(() => GuardedSet(0, "publish", "#steps[0]"), "attribute_not_exists on list index 0 of a two-element list");
        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(unchanged.GetValueOrDefault("steps"), L(steps)),
            $"after two refused updates the list reads {Py.Repr(unchanged.GetValueOrDefault("steps"))}, expected {Py.Repr(steps)}");

        await GuardedSet(2, "publish", "#steps[2]");
        var appended = (await ddb.ConsistentItem(table, key))!;
        var want = L([.. steps, S("publish")]);
        Ensure(
            Py.Equal(appended.GetValueOrDefault("steps"), want),
            "a SET guarded by attribute_not_exists on index 2 left the list at " +
            $"{Py.Repr(appended.GetValueOrDefault("steps"))}, expected {Py.Repr(want)}");

        await Refused(() => GuardedSet(2, "archive", "#steps[2]"), "attribute_not_exists on index 2 once it was appended");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final.GetValueOrDefault("steps"), want),
            $"the repeated guarded append changed the list to {Py.Repr(final.GetValueOrDefault("steps"))}, " +
            $"expected {Py.Repr(want)}");
    }

    /// <summary>Assert <paramref name="fn"/> fails its condition with the exact code and message.</summary>
    private static async Task Refused(Func<Task<UpdateItemResponse>> fn, string what)
    {
        var got = (await Refusal(fn, answer => $"{what} was applied, but its condition is false: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"{what} gave {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
    }
}
