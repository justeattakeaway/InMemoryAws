// Translated from behavioral/dynamodb/check_update_item_if_not_exists_treats_stored_null_as_present.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-treats-stored-null-as-present</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsTreatsStoredNullAsPresent
{
    private const string Check = "update-item-if-not-exists-treats-stored-null-as-present";

    /// <summary>
    /// An attribute holding the NULL type exists, so if_not_exists yields it, at the top level and
    /// inside a map, while the same expression writes the fallback where the path is absent.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-treats-stored-null-as-present")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ine-null-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitSeconds(ctx, reserve: 5.0, floor: 10.0) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(WaitSeconds(ctx) / 2)));

        var holder = Item(("pk", S("nulls")));
        var empty = Item(("pk", S("bare")));
        await ddb.PutItemAsync(table, Item(("pk", S("nulls")), ("handled_by", Null()), ("prefs", M(("tz", Null())))));
        await ddb.PutItemAsync(table, Item(("pk", S("bare")), ("prefs", M())));

        const string expr =
            "SET handled_by = if_not_exists(handled_by, :who), " +
            "prefs.tz = if_not_exists(prefs.tz, :zone)";
        Dictionary<string, AttributeValue> Values() => Item((":who", S("ops-team")), (":zone", S("UTC")));

        var kept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = holder,
            UpdateExpression = expr,
            ExpressionAttributeValues = Values(),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(kept, Item(("handled_by", Null()), ("prefs", M(("tz", Null()))))),
            $"if_not_exists over stored NULL values returned {Py.Repr(kept)}, expected both NULLs kept");

        // The legal neighbour: both paths absent, so each fallback is written.
        var filled = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = empty,
            UpdateExpression = expr,
            ExpressionAttributeValues = Values(),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(filled, Item(("handled_by", S("ops-team")), ("prefs", M(("tz", S("UTC")))))),
            $"if_not_exists over absent paths returned {Py.Repr(filled)}, expected both fallbacks");

        // A condition sees the stored NULL as an existing attribute too.
        var present = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = holder,
            UpdateExpression = "SET seen = :yes",
            ConditionExpression = "attribute_exists(handled_by) AND attribute_type(handled_by, :null)",
            ExpressionAttributeValues = Item((":yes", Bool(true)), (":null", S("NULL"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(present, Item(("seen", Bool(true)))),
            $"a condition requiring a NULL-typed handled_by returned {Py.Repr(present)}");

        var stored = await ddb.ConsistentItem(table, holder);
        Ensure(
            Py.Equal(stored, Item(
                ("pk", S("nulls")),
                ("handled_by", Null()),
                ("prefs", M(("tz", Null()))),
                ("seen", Bool(true)))),
            $"the item holding NULLs now reads {Py.Repr(stored)}");
        var bare = await ddb.ConsistentItem(table, empty);
        Ensure(
            Py.Equal(bare, Item(("pk", S("bare")), ("handled_by", S("ops-team")), ("prefs", M(("tz", S("UTC")))))),
            $"the item without the attributes now reads {Py.Repr(bare)}");
    }
}
