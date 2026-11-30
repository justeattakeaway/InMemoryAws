// Translated from behavioral/dynamodb/check_update_item_add_string_set_unions_with_stored_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-string-set-unions-with-stored-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddStringSetUnionsWithStoredSet
{
    private const string Check = "update-item-add-string-set-unions-with-stored-set";

    /// <summary>
    /// ADD of a string set merges it into a stored string set as a union with no duplicates,
    /// and on an absent attribute it stores the operand set itself.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-string-set-unions-with-stored-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ssadd-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("colours")));
        await ddb.PutItemAsync(table, Item(("pk", S("colours")), ("palette", SS("red", "teal"))));

        var answer = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD palette :more, extras :seed",
            ExpressionAttributeValues = Item((":more", SS("teal", "amber", "plum")), (":seed", SS("ochre"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var returned = answer.Attributes ?? [];
        Ensure(
            Py.Equal(Sorted(returned.Keys), new[] { "extras", "palette" }),
            $"UPDATED_NEW should name exactly the two ADD targets, got {Py.Repr(Sorted(returned.Keys))}");
        string[] union = ["amber", "plum", "red", "teal"];
        Ensure(
            Py.Equal(Sorted(returned["palette"].SS), union),
            $"UPDATED_NEW palette was {Py.Repr(returned["palette"])}, expected the union of both sets");

        var item = await ddb.ConsistentItem(table, key) ?? [];
        var palette = item.GetValueOrDefault("palette");
        var paletteTypes = palette is null ? [] : Py.Boto(palette).Keys.ToList();
        Ensure(Py.Equal(paletteTypes, new[] { "SS" }), $"palette is no longer a string set: {Py.Repr(palette)}");
        Ensure(
            Py.Equal(Sorted(palette!.SS), union),
            $"stored palette {Py.Repr(Sorted(palette.SS))}: expected each member once, the shared 'teal' " +
            "not duplicated");
        Ensure(
            Py.Equal(item.GetValueOrDefault("extras"), SS("ochre")),
            $"ADD onto an absent attribute should store the operand set, got {Py.Repr(item.GetValueOrDefault("extras"))}");

        // A repeated ADD of members already present leaves the set as it is.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD palette :again",
            ExpressionAttributeValues = Item((":again", SS("red", "plum"))),
        });
        var again = (await ddb.ConsistentItem(table, key) ?? []).GetValueOrDefault("palette");
        Ensure(Py.Equal(Sorted(again?.SS), union), $"re-adding present members changed the set to {Py.Repr(again)}");
    }
}
