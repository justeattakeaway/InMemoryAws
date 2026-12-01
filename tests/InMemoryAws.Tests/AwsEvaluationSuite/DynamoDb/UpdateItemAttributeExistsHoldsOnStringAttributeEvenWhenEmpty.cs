// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_string_attribute_even_when_empty.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-string-attribute-even-when-empty</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnStringAttributeEvenWhenEmpty
{
    private const string Check = "update-item-attribute-exists-holds-on-string-attribute-even-when-empty";

    /// <summary>
    /// attribute_exists holds on a String attribute, the empty string included, so UpdateItem
    /// writes; attribute_exists on an absent attribute and attribute_not_exists on the String fail
    /// and leave the item as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-string-attribute-even-when-empty")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-aes-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("ticket-31")));
        await ddb.PutItemAsync(table, Item(("id", S("ticket-31")), ("owner", S("rivera")), ("note", S("")), ("stage", S("open"))));

        Task<UpdateItemResponse> Move(string condition, string path, string stage) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stage = :s",
            ConditionExpression = condition,
            ExpressionAttributeNames = Names(("#a", path)),
            ExpressionAttributeValues = Item((":s", S(stage))),
            ReturnValues = ReturnValue.ALL_NEW,
        });

        async Task<(string? Code, string? Message)> CodeAndMessageOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"expected a refusal, the update went through: {answer}")).CodeAndMessage();

        var first = await Move("attribute_exists(#a)", "owner", "triaged");
        Ensure(
            Py.Equal(first.Attributes["stage"], S("triaged")),
            $"attribute_exists on a non-empty String left stage {Py.Repr(first.Attributes)}");
        var second = await Move("attribute_exists(#a)", "note", "assigned");
        Ensure(
            Py.Equal(second.Attributes["stage"], S("assigned")),
            $"attribute_exists on an empty String left stage {Py.Repr(second.Attributes)}");
        Ensure(
            Py.Equal(second.Attributes["note"], S("")),
            $"the empty String read back as {Py.Repr(second.Attributes.GetValueOrDefault("note"))}");

        var absent = await CodeAndMessageOf(() => Move("attribute_exists(#a)", "assignee", "escalated"));
        Ensure(Py.Equal(absent, ConditionFailed), $"attribute_exists on an attribute the item lacks gave {Py.Repr(absent)}");
        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unchanged, second.Attributes),
            $"the item changed after attribute_exists on an absent attribute failed: {Py.Repr(unchanged)}");

        var refused = await CodeAndMessageOf(() => Move("attribute_not_exists(#a)", "owner", "closed"));
        Ensure(Py.Equal(refused, ConditionFailed), $"attribute_not_exists on a present String gave {Py.Repr(refused)}");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored["stage"], S("assigned")),
            $"stage is {Py.Repr(stored["stage"])} after the refused update, expected 'assigned'");
        Ensure(
            Py.Equal(stored["owner"], S("rivera")) && Py.Equal(stored["note"], S("")),
            $"the String attributes changed: {Py.Repr(stored)}");
    }
}
