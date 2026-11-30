// Translated from behavioral/dynamodb/check_update_item_if_not_exists_on_number_types_the_fallback_only_when_chosen.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-on-number-types-the-fallback-only-when-chosen</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsOnNumberTypesTheFallbackOnlyWhenChosen
{
    private const string Check = "update-item-if-not-exists-on-number-types-the-fallback-only-when-chosen";

    /// <summary>
    /// if_not_exists on a stored Number yields that Number whatever the fallback's type, so
    /// arithmetic over it succeeds; the same expression on an item without the attribute is
    /// refused because the chosen fallback is a String, and that item is left as it was.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-on-number-types-the-fallback-only-when-chosen")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);
        var holder = Item(("pk", S("holder")));
        var lacker = Item(("pk", S("lacker")));
        await ddb.PutItemAsync(table, Item(("pk", S("holder")), ("tier", N("7.25"))));
        await ddb.PutItemAsync(table, Item(("pk", S("lacker")), ("note", S("keep"))));

        var got = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = holder,
            UpdateExpression = "SET picked = if_not_exists(tier, :word), bumped = if_not_exists(tier, :word) + :one",
            ExpressionAttributeValues = Item((":word", S("none")), (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(got, Item(("picked", N("7.25")), ("bumped", N("8.25")))),
            $"on a stored Number the function must yield it and add 1; UPDATED_NEW was {Py.Repr(got)}");

        got = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = lacker,
            UpdateExpression = "SET picked = if_not_exists(tier, :word), bumped = if_not_exists(tier, :zero) + :one",
            ExpressionAttributeValues = Item((":word", S("none")), (":one", N("1")), (":zero", N("0"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(got, Item(("picked", S("none")), ("bumped", N("1")))),
            $"on an absent attribute the function must yield its fallback; UPDATED_NEW was {Py.Repr(got)}");

        var refused = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = lacker,
                UpdateExpression = "SET bumped = if_not_exists(tier, :word) + :one, note = :one",
                ExpressionAttributeValues = Item((":word", S("none")), (":one", N("1"))),
            }),
            answer => $"expected a refusal, the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(refused, ("ValidationException", IncorrectOperandType)),
            $"adding 1 to a String fallback must be refused with {Py.Repr(IncorrectOperandType)}; got {Py.Repr(refused)}");

        var lackerItem = await ddb.ConsistentItem(table, lacker);
        var holderItem = await ddb.ConsistentItem(table, holder);
        Ensure(
            Py.Equal(lackerItem, Item(("pk", S("lacker")), ("note", S("keep")), ("picked", S("none")), ("bumped", N("1")))),
            $"the refused update must change nothing on the item without the attribute: {Py.Repr(lackerItem)}");
        Ensure(
            Py.Equal(holderItem, Item(("pk", S("holder")), ("tier", N("7.25")), ("picked", N("7.25")), ("bumped", N("8.25")))),
            $"the stored Number must be read, never replaced by the fallback: {Py.Repr(holderItem)}");
    }

    /// <summary>The check's <c>_make_table</c>: the one-key table, dropped (and waited out) on cleanup.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-ine-num-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return name;
    }
}
