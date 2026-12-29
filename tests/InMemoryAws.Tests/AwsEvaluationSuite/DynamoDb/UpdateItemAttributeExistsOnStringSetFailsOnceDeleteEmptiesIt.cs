// Translated from behavioral/dynamodb/check_update_item_attribute_exists_on_string_set_fails_once_delete_empties_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-on-string-set-fails-once-delete-empties-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsOnStringSetFailsOnceDeleteEmptiesIt
{
    private const string Check = "update-item-attribute-exists-on-string-set-fails-once-delete-empties-it";

    /// <summary>
    /// attribute_exists() holds on a String Set while any member remains; once DELETE removes its
    /// last member the attribute is gone, attribute_exists() fails the update with
    /// ConditionalCheckFailedException and attribute_not_exists() holds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-on-string-set-fails-once-delete-empties-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ssx-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var key = Item(("id", S("set-1")));
        await ddb.PutItemAsync(table, Spread(key, ("labels", SS("amber", "slate"))));

        Task<UpdateItemResponse> CounterIf(string condition, string step) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #n = :n",
            ConditionExpression = $"{condition}(#l)",
            ExpressionAttributeNames = Names(("#l", "labels"), ("#n", "step")),
            ExpressionAttributeValues = Item((":n", N(step))),
        });

        Task DropMember(string member) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE #l :gone",
            ExpressionAttributeNames = Names(("#l", "labels")),
            ExpressionAttributeValues = Item((":gone", SS(member))),
        });

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        await CounterIf("attribute_exists", "1");
        await DropMember("amber");
        var item = await Read();
        Ensure(Py.Equal(item.GetValueOrDefault("labels"), SS("slate")), $"after one DELETE labels read {Py.Repr(item)}");
        await CounterIf("attribute_exists", "2");
        Ensure(
            Py.Equal((await Read()).GetValueOrDefault("step"), N("2")),
            "attribute_exists on a one-member set did not apply");

        await DropMember("slate");
        item = await Read();
        Ensure(!item.ContainsKey("labels"), $"DELETE of the last member left the set behind: {Py.Repr(item)}");

        var got = await RefusedWith(
            () => CounterIf("attribute_exists", "3"),
            answer => $"the update applied although its condition should fail: {answer}");
        Ensure(
            got == ConditionFailed,
            $"attribute_exists(labels) after the set was emptied: expected {Py.Repr(ConditionFailed)}, got {Py.Repr(got)}");
        Ensure(Py.Equal((await Read()).GetValueOrDefault("step"), N("2")), "a failed attribute_exists still advanced step");

        await CounterIf("attribute_not_exists", "4");
        item = await Read();
        Ensure(
            Py.Equal(item.GetValueOrDefault("step"), N("4")) && !item.ContainsKey("labels"),
            $"attribute_not_exists(labels) on the emptied set did not apply cleanly: {Py.Repr(item)}");
    }
}
