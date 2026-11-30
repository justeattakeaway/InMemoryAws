// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_accepts_stored_map_operand.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-accepts-stored-map-operand</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsAcceptsStoredMapOperand
{
    private const string Check = "update-item-attribute-not-exists-accepts-stored-map-operand";

    /// <summary>
    /// UpdateItem accepts attribute_not_exists on a Map: an empty stored map exists and blocks
    /// the write, a key absent inside it satisfies the condition, and an item lacking it is written.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-accepts-stored-map-operand")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-anem-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var withMap = Item(("acct", S("cobalt")), ("settings", M()));
        var without = Item(("acct", S("amber")));
        await ddb.PutItemAsync(table, withMap);
        await ddb.PutItemAsync(table, without);

        UpdateItemRequest Whole(Dictionary<string, AttributeValue> key) => new()
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #cfg = :cfg",
            ConditionExpression = "attribute_not_exists(#cfg)",
            ExpressionAttributeNames = Names(("#cfg", "settings")),
            ExpressionAttributeValues = Item((":cfg", M(("tz", S("UTC"))))),
        };

        var withMapKey = Item(("acct", withMap["acct"]));
        var withoutKey = Item(("acct", without["acct"]));
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(Whole(withMapKey)),
            answer => $"the write was expected to be blocked by its condition: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a stored empty Map answered {Py.Repr(got)}");
        var held = await ddb.ConsistentItem(table, withMapKey);
        Ensure(Py.Equal(held, withMap), $"the blocked update rewrote the item to {Py.Repr(held)}");

        // A key missing inside the existing map does not exist, so the nested condition holds.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = withMapKey,
            UpdateExpression = "SET #cfg.#tz = :tz",
            ConditionExpression = "attribute_not_exists(#cfg.#tz)",
            ExpressionAttributeNames = Names(("#cfg", "settings"), ("#tz", "tz")),
            ExpressionAttributeValues = Item((":tz", S("UTC"))),
        });
        var nested = (await ddb.ConsistentItem(table, withMapKey))!;
        Ensure(
            Py.Equal(nested["settings"], M(("tz", S("UTC")))),
            $"the nested attribute_not_exists update left settings {Py.Repr(nested["settings"])}");

        // The neighbour: the whole-map request on an item with no settings attribute is applied.
        await ddb.UpdateItemAsync(Whole(withoutKey));
        var created = await ddb.ConsistentItem(table, withoutKey);
        Ensure(
            Py.Equal(created, Item(("acct", S("amber")), ("settings", M(("tz", S("UTC")))))),
            $"the accepted update on an item lacking settings left {Py.Repr(created)}");
    }
}
