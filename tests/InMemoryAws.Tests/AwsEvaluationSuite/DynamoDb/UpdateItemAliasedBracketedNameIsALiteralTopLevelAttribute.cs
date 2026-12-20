// Translated from behavioral/dynamodb/check_update_item_aliased_bracketed_name_is_a_literal_top_level_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-aliased-bracketed-name-is-a-literal-top-level-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAliasedBracketedNameIsALiteralTopLevelAttribute
{
    private const string Check = "update-item-aliased-bracketed-name-is-a-literal-top-level-attribute";

    /// <summary>
    /// An alias whose name holds brackets names one top-level attribute, so SET and REMOVE through
    /// it never touch the list element spelled the same way, and both may share one expression.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ExpressionAttributeNames.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-aliased-bracketed-name-is-a-literal-top-level-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-brname-");
        await ddb.CreateKeyedTable(table, "rack", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("rack", S("r-7")));
        await ddb.PutItemAsync(table, Item(("rack", S("r-7")), ("slots", L(S("disk"), S("fan")))));
        var literal = Names(("#lit", "slots[0]"));

        Task<Dictionary<string, AttributeValue>?> Stored() => ddb.ConsistentItem(table, key);

        var created = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #lit = :tag",
            ExpressionAttributeNames = literal,
            ExpressionAttributeValues = Item((":tag", S("label"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(created.Attributes, Item(("slots[0]", S("label")))),
            $"SET through an alias for 'slots[0]' returned {Py.Repr(created.Attributes)}");
        var item = await Stored();
        Ensure(
            Py.Equal(item, Item(("rack", S("r-7")), ("slots", L(S("disk"), S("fan"))), ("slots[0]", S("label")))),
            $"the aliased SET must add a top-level 'slots[0]' and leave the list alone: {Py.Repr(item)}");

        // The literal attribute and the list element are different paths, so one SET may name both.
        var both = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #lit = :next, slots[0] = :part",
            ExpressionAttributeNames = literal,
            ExpressionAttributeValues = Item((":next", S("relabel")), (":part", S("psu"))),
            ReturnValues = ReturnValue.UPDATED_OLD,
        });
        Ensure(
            Py.Equal(both.Attributes, Item(("slots[0]", S("label")), ("slots", L(S("disk"))))),
            $"UPDATED_OLD for the literal name and the list element was {Py.Repr(both.Attributes)}");
        item = (await Stored())!;
        Ensure(
            Py.Equal(item.GetValueOrDefault("slots"), L(S("psu"), S("fan"))),
            $"the unaliased slots[0] must replace the first list element: {Py.Repr(item.GetValueOrDefault("slots"))}");
        Ensure(
            Py.Equal(item.GetValueOrDefault("slots[0]"), S("relabel")),
            $"the aliased name must hold the new literal value: {Py.Repr(item.GetValueOrDefault("slots[0]"))}");

        var gone = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE #lit",
            ConditionExpression = "attribute_exists(#lit)",
            ExpressionAttributeNames = literal,
            ReturnValues = ReturnValue.ALL_NEW,
        });
        Ensure(
            Py.Equal(gone.Attributes, Item(("rack", S("r-7")), ("slots", L(S("psu"), S("fan"))))),
            $"REMOVE through the alias must drop only the literal attribute: {Py.Repr(gone.Attributes)}");

        var projected = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = table,
            Key = key,
            ConsistentRead = true,
            ProjectionExpression = "#lit, slots[1]",
            ExpressionAttributeNames = literal,
        })).Item;
        Ensure(
            Py.Equal(projected, Item(("slots", L(S("fan"))))),
            $"projecting the removed literal and slots[1] returned {Py.Repr(projected)}");
    }
}
