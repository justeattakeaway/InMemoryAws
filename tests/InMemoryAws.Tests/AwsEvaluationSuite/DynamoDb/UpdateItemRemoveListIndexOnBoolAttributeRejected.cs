// Translated from behavioral/dynamodb/check_update_item_remove_list_index_on_bool_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-list-index-on-bool-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveListIndexOnBoolAttributeRejected
{
    private const string Check = "update-item-remove-list-index-on-bool-attribute-rejected";

    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE of a list index on a Boolean attribute is refused, alone or beside a valid list
    /// removal, and leaves the item whole; the same index on a List, and the Boolean itself, remove.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-list-index-on-bool-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);
        var key = Item(("pk", S("switch")));
        var original = Item(("pk", S("switch")), ("enabled", Bool(true)), ("steps", L(Bool(true), S("drain"))));
        await ddb.PutItemAsync(table, original);

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        Task<UpdateItemResponse> Remove(string expression) =>
            ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = expression });

        var alone = (await Refusal(
            () => Remove("REMOVE enabled[0]"),
            result => $"expected a refusal, the call succeeded: {result}")).CodeAndMessage();
        Ensure(
            Py.Equal(alone, ("ValidationException", BadPath)),
            $"an index into a Boolean must be refused with {Py.Repr(BadPath)}; got {Py.Repr(alone)}");
        var after = await Stored();
        Ensure(Py.Equal(after, original), $"the refused REMOVE changed the item: {Py.Repr(after)}");

        var paired = (await Refusal(
            () => Remove("REMOVE steps[1], enabled[0]"),
            result => $"expected a refusal, the call succeeded: {result}")).CodeAndMessage();
        Ensure(
            Py.Equal(paired, ("ValidationException", BadPath)),
            $"the Boolean index beside a valid one must be refused with {Py.Repr(BadPath)}; got {Py.Repr(paired)}");
        after = await Stored();
        Ensure(
            Py.Equal(after, original),
            $"the valid list removal in a refused expression must not apply: {Py.Repr(after)}");

        await Remove("REMOVE steps[1]");
        after = await Stored();
        Ensure(
            Py.Equal(after.GetValueOrDefault("steps"), L(Bool(true))),
            $"REMOVE steps[1] on the List must drop its second element; steps is {Py.Repr(after.GetValueOrDefault("steps"))}");

        await Remove("REMOVE enabled");
        after = await Stored();
        Ensure(
            Py.Equal(after, Item(("pk", S("switch")), ("steps", L(Bool(true))))),
            $"REMOVE of the whole Boolean must drop it and nothing else: {Py.Repr(after)}");
    }

    /// <summary>The check's <c>_make_table</c>: a one-key table, dropped (and waited out) at cleanup.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-rm-bool-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return name;
    }
}
