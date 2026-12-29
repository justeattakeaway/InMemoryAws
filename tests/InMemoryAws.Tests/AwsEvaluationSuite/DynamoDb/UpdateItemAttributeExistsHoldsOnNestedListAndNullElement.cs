// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_nested_list_and_null_element.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-nested-list-and-null-element</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnNestedListAndNullElement
{
    private const string Check = "update-item-attribute-exists-holds-on-nested-list-and-null-element";

    /// <summary>
    /// attribute_exists holds on a List inside a Map and on a NULL list element, so each guarded
    /// update applies; past the list's end or on an absent map key it is false and writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-nested-list-and-null-element")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-exlist-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("trip")));
        var legs = L(Null(), S("ship"));
        await ddb.PutItemAsync(table, Spread(key, ("itin", M(("legs", legs))), ("hits", N("0"))));

        Task<UpdateItemResponse> Hit(string condition) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var applied = new List<string>();
        foreach (var condition in new[]
        {
            "attribute_exists(itin.legs)",
            "attribute_exists(itin.legs[0])",
            "attribute_exists(itin.legs[1])",
        })
        {
            applied.Add((await Hit(condition)).Attributes["hits"].N);
        }

        Ensure(
            applied.SequenceEqual(["1", "2", "3"]),
            $"attribute_exists on the nested list, its NULL and its String element gave {Py.Repr(applied)}");

        foreach (var condition in new[] { "attribute_exists(itin.legs[2])", "attribute_exists(itin.memo)" })
        {
            var got = await RefusedWith(
                () => Hit(condition),
                answer => $"the update was expected to be refused but was applied: {answer}");
            Ensure(got == ConditionFailed, $"{condition} on an absent path answered {Py.Repr(got)}");
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["hits"], N("3")), $"final hits {Py.Repr(final["hits"])}, expected exactly 3");
        Ensure(Py.Equal(final["itin"], M(("legs", legs))), $"the map the conditions read changed: {Py.Repr(final["itin"])}");
    }
}
