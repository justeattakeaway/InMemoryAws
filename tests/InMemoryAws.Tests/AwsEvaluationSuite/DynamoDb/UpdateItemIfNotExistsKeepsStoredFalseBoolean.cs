// Translated from behavioral/dynamodb/check_update_item_if_not_exists_keeps_stored_false_boolean.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-keeps-stored-false-boolean</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsKeepsStoredFalseBoolean
{
    private const string Check = "update-item-if-not-exists-keeps-stored-false-boolean";

    /// <summary>
    /// SET a = if_not_exists(a, :d) on a stored BOOL false keeps false, even when :d is another
    /// type, while the same expression on an item without the attribute writes the default.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-keeps-stored-false-boolean")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ine-bool-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitSeconds(ctx, reserve: 5.0, floor: 10.0) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(WaitSeconds(ctx) / 2)));

        await ddb.PutItemAsync(table, Item(("pk", S("has-flag")), ("enabled", Bool(false)), ("note", S("kept"))));
        await ddb.PutItemAsync(table, Item(("pk", S("no-flag")), ("note", S("kept"))));

        const string expr = "SET enabled = if_not_exists(enabled, :fallback)";

        // A stored false is a present attribute: the function yields the stored value.
        var kept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("has-flag"))),
            UpdateExpression = expr,
            ExpressionAttributeValues = Item((":fallback", Bool(true))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(kept, Item(("enabled", Bool(false)))),
            $"if_not_exists over a stored BOOL false returned {Py.Repr(kept)}, expected the stored false");

        // A fallback of a different type does not coerce or replace the stored BOOL.
        var keptTyped = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("has-flag"))),
            UpdateExpression = expr,
            ExpressionAttributeValues = Item((":fallback", N("1"))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(keptTyped["enabled"], Bool(false)),
            $"a Number fallback changed the stored BOOL to {Py.Repr(keptTyped["enabled"])}");

        // The legal neighbour: the attribute is absent, so the fallback is written.
        var added = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("no-flag"))),
            UpdateExpression = expr,
            ExpressionAttributeValues = Item((":fallback", Bool(true))),
            ReturnValues = ReturnValue.UPDATED_OLD,
        });
        Ensure(
            added.Attributes is null,
            $"UPDATED_OLD for a newly written attribute returned {Py.Repr(added.Attributes)}");

        var withFlag = await StoredItem(ddb, table, "has-flag");
        Ensure(
            Py.Equal(withFlag, Item(("pk", S("has-flag")), ("enabled", Bool(false)), ("note", S("kept")))),
            $"item with a stored false now reads {Py.Repr(withFlag)}");
        var withoutFlag = await StoredItem(ddb, table, "no-flag");
        Ensure(
            Py.Equal(withoutFlag, Item(("pk", S("no-flag")), ("enabled", Bool(true)), ("note", S("kept")))),
            $"item without the attribute now reads {Py.Repr(withoutFlag)}, expected the fallback true");
    }

    /// <summary>The check's <c>_wait_s</c>: what the budget leaves, less a reserve, never below the floor.</summary>
    private static double WaitSeconds(FidelityContext ctx, double reserve = 20.0, double floor = 30.0) =>
        Math.Max(floor, ctx.TimeLeftSeconds - reserve);

    /// <summary>The check's <c>_stored</c>: a consistent read of the item under <paramref name="pk"/>.</summary>
    private static async Task<Dictionary<string, AttributeValue>?> StoredItem(IAmazonDynamoDB ddb, string table, string pk) =>
        await ddb.ConsistentItem(table, Item(("pk", S(pk))));
}
