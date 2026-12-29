// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_guards_string_set_creation_once.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-guards-string-set-creation-once</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsGuardsStringSetCreationOnce
{
    private const string Check = "update-item-attribute-not-exists-guards-string-set-creation-once";

    /// <summary>
    /// attribute_not_exists on a String Set holds on a missing item, so ADD creates item and set;
    /// once the set exists it is false and returns the held set, while attribute_exists then holds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-guards-string-set-creation-once")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nxss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("palette")));

        Task<UpdateItemResponse> AddColours(
            string condition, string[] colours, ReturnValue? returnValues = null, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD colours :c",
                ConditionExpression = condition,
                ExpressionAttributeValues = Item((":c", SS(colours))),
                ReturnValues = returnValues,
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        var created = await AddColours("attribute_not_exists(colours)", ["red", "blue"], returnValues: ReturnValue.ALL_NEW);
        Ensure(
            Sorted(created.Attributes["colours"].SS).SequenceEqual(["blue", "red"]),
            $"the guarded ADD on a missing item returned {Py.Repr(created.Attributes)}");
        Ensure(
            created.Attributes.Keys.ToHashSet().SetEquals(["pk", "colours"]),
            $"the created item holds {Py.Repr(Sorted(created.Attributes.Keys))}, expected pk and colours only");

        var exc = await Refusal(
            () => AddColours("attribute_not_exists(colours)", ["green"], onFailure: ReturnValuesOnConditionCheckFailure.ALL_OLD),
            answer => $"the update was expected to be refused but was applied: {answer}");
        var err = exc.CodeAndMessage();
        Ensure(err == ConditionFailed, $"attribute_not_exists on a held String Set answered {Py.Repr(err)}");
        var held = exc.OldItem();
        Ensure(
            held is not null && Sorted(held["colours"].SS).SequenceEqual(["blue", "red"]),
            $"the failed condition returned {Py.Repr(held)} as the item, expected the held set");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Sorted(stored["colours"].SS).SequenceEqual(["blue", "red"]),
            $"a failed condition still changed the set: {Py.Repr(stored["colours"])}");

        var merged = await AddColours("attribute_exists(colours)", ["green"], returnValues: ReturnValue.UPDATED_NEW);
        Ensure(
            Sorted(merged.Attributes["colours"].SS).SequenceEqual(["blue", "green", "red"]),
            $"attribute_exists on the held set did not let ADD merge: {Py.Repr(merged.Attributes)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Sorted(final["colours"].SS).SequenceEqual(["blue", "green", "red"]),
            $"final colours {Py.Repr(final["colours"])}, expected blue, green and red");
    }
}
