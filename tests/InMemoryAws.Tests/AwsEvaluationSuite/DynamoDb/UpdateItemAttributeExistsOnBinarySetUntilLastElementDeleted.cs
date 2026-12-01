// Translated from behavioral/dynamodb/check_update_item_attribute_exists_on_binary_set_until_last_element_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-on-binary-set-until-last-element-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsOnBinarySetUntilLastElementDeleted
{
    private const string Check = "update-item-attribute-exists-on-binary-set-until-last-element-deleted";

    /// <summary>
    /// attribute_exists holds for a binary set, so guarded DELETE actions apply; deleting the last
    /// element removes the attribute, after which the same guard refuses the update.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-on-binary-set-until-last-element-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bsexists-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("digest-holder")));
        byte[] low = [0x00, 0x01];
        byte[] high = [0xfe, 0xff];
        await ddb.PutItemAsync(table, Item(("id", S("digest-holder")), ("digests", BS(low, high))));

        Task<UpdateItemResponse> Drop(byte[] member) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE #d :gone",
            ConditionExpression = "attribute_exists(#d)",
            ExpressionAttributeNames = Names(("#d", "digests")),
            ExpressionAttributeValues = Item((":gone", BS(member))),
        });

        await Drop(high);
        var oneLeft = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(oneLeft.GetValueOrDefault("digests"), BS(low)),
            "after a guarded DELETE of one element the binary set reads " +
            $"{Py.Repr(oneLeft.GetValueOrDefault("digests"))}, expected only {Py.Repr(low)}");

        await Drop(low);
        var emptied = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(emptied, key),
            $"deleting the last element of the binary set left the item as {Py.Repr(emptied)}, " +
            $"expected only the key {Py.Repr(key)}");

        var got = (await Refusal(
            () => Drop(low),
            answer => $"attribute_exists on the removed binary set was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ConditionFailed),
            $"attribute_exists on the removed binary set gave {Py.Repr(got)}, " +
            $"expected {Py.Repr(ConditionFailed)}");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(final, key), $"the refused update changed the item to {Py.Repr(final)}, expected {Py.Repr(key)}");
    }
}
