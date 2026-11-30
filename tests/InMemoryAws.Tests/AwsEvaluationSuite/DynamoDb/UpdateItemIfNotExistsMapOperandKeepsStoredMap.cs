// Translated from behavioral/dynamodb/check_update_item_if_not_exists_map_operand_keeps_stored_map.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-map-operand-keeps-stored-map</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsMapOperandKeepsStoredMap
{
    private const string Check = "update-item-if-not-exists-map-operand-keeps-stored-map";

    private static AttributeValue Stored => M(("member_tier", S("gold")), ("joined_year", N("2019")));

    private static AttributeValue Default => M(("member_tier", S("basic")), ("opt_flags", L(Bool(true))));

    /// <summary>
    /// `SET m = if_not_exists(m, :map)` leaves a stored Map whole rather than merging the default in,
    /// writes the default where `m` is absent, and works on a nested key under an existing Map.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-map-operand-keeps-stored-map")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await ActiveTable(ctx, ddb);
        var key = Item(("id", S("member")));

        await ddb.PutItemAsync(table, Item(("id", S("member")), ("user_profile", Stored)));

        var kept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET user_profile = if_not_exists(user_profile, :dflt)",
            ExpressionAttributeValues = Item((":dflt", Default)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(kept, Item(("user_profile", Stored))),
            $"if_not_exists on a present Map returned {Py.Repr(kept)}, expected the stored map unchanged");

        var nestedNew = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET user_profile.home_area = if_not_exists(user_profile.home_area, :r)",
            ExpressionAttributeValues = Item((":r", S("west"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(nestedNew, Item(("user_profile", M(("home_area", S("west")))))),
            $"if_not_exists on an absent key of a present Map returned {Py.Repr(nestedNew)}");

        var nestedKept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET user_profile.member_tier = if_not_exists(user_profile.member_tier, :t)",
            ExpressionAttributeValues = Item((":t", S("basic"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(nestedKept, Item(("user_profile", M(("member_tier", S("gold")))))),
            $"if_not_exists on a present key of a Map returned {Py.Repr(nestedKept)}, expected member_tier gold");

        var filled = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET user_settings = if_not_exists(user_settings, :dflt)",
            ExpressionAttributeValues = Item((":dflt", Default)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(filled, Item(("user_settings", Default))),
            $"if_not_exists on an absent attribute returned {Py.Repr(filled)}, expected the default map");

        var item = await ddb.ConsistentItem(table, key);
        var expectedProfile = M(("member_tier", S("gold")), ("joined_year", N("2019")), ("home_area", S("west")));
        Ensure(
            Py.Equal(item, Item(("id", S("member")), ("user_profile", expectedProfile), ("user_settings", Default))),
            $"a consistent read after the updates returned {Py.Repr(item)}");
    }

    /// <summary>The check's <c>_active_table</c>: create the table, register its cleanup, and wait until it is ACTIVE.</summary>
    private static async Task<string> ActiveTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-ine-map-");
        await ddb.CreateKeyedTable(name, "id", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        var limit = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        await ddb.UntilActive(name, limit, _ => $"table not ACTIVE within {limit:F0}s");
        return name;
    }
}
