// Translated from behavioral/dynamodb/check_update_item_attribute_type_list_matches_only_l.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-type-list-matches-only-l</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeTypeListMatchesOnlyL
{
    private const string Check = "update-item-attribute-type-list-matches-only-l";

    /// <summary>
    /// attribute_type(path, "L") is true for a List attribute and lets UpdateItem write, while "M" on
    /// the same List is false and refuses it; a list element path is typed by the element it holds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-type-list-matches-only-l")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-atlist-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("recipe")));
        var steps = L(S("mix"), N("40"), M(("oven", Bool(true))));
        await ddb.PutItemAsync(table, Item(("pk", S("recipe")), ("steps", steps)));

        Task<UpdateItemResponse> Stamp(string path, string typeToken, string mark) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET checked = :m",
            ConditionExpression = $"attribute_type({path}, :t)",
            ExpressionAttributeNames = Names(("#s", "steps")),
            ExpressionAttributeValues = Item((":t", S(typeToken)), (":m", S(mark))),
            ReturnValues = ReturnValue.ALL_NEW,
        });

        async Task<(string? Code, string? Message)> ConditionFailure(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"expected the condition to fail, but the update went through: {answer}")).CodeAndMessage();

        var whole = await Stamp("#s", "L", "as-list");
        Ensure(
            Py.Equal(whole.Attributes, Item(("pk", S("recipe")), ("steps", steps), ("checked", S("as-list")))),
            $"attribute_type L on a List did not apply the update: {Py.Repr(whole.Attributes)}");
        var element = await Stamp("#s[1]", "N", "element-number");
        Ensure(
            Py.Equal(element.Attributes.GetValueOrDefault("checked"), S("element-number")),
            $"attribute_type N on a Number list element did not apply: {Py.Repr(element.Attributes)}");

        var got = await ConditionFailure(() => Stamp("#s", "M", "as-map"));
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_type M on a List attribute gave {Py.Repr(got)}");
        got = await ConditionFailure(() => Stamp("#s[2]", "L", "element-list"));
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_type L on a Map list element gave {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = Item(("pk", S("recipe")), ("steps", steps), ("checked", S("element-number")));
        Ensure(Py.Equal(stored, expected), $"after the refused writes the item is {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
