// Translated from behavioral/dynamodb/check_update_item_begins_with_on_stored_list_rejected_while_its_first_element_applies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-stored-list-rejected-while-its-first-element-applies</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnStoredListRejectedWhileItsFirstElementApplies
{
    private const string Check = "update-item-begins-with-on-stored-list-rejected-while-its-first-element-applies";

    /// <summary>
    /// begins_with does not look inside a List: on the List path it fails UpdateItem's condition
    /// even when the first element starts with the prefix, which on that element's index path applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-stored-list-rejected-while-its-first-element-applies")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwlist-");
        await ddb.CreateKeyedTable(table, "trip", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("trip", S("loop-12")));
        var stops = L(S("north-gate"), S("mill-yard"));
        await ddb.PutItemAsync(table, Item(("trip", S("loop-12")), ("stops", stops), ("state", S("planned"))));

        Task<UpdateItemResponse> Mark(string path, string state) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :state",
            ConditionExpression = $"begins_with({path}, :pre)",
            ExpressionAttributeNames = Names(("#st", "state"), ("#r", "stops")),
            ExpressionAttributeValues = Item((":pre", S("north")), (":state", S(state))),
            ReturnValues = ReturnValue.ALL_NEW,
        });

        var first = await Mark("#r[0]", "boarding");
        Ensure(
            Py.Equal(first.Attributes, Item(("trip", S("loop-12")), ("stops", stops), ("state", S("boarding")))),
            $"the prefix on the first List element did not apply: {Py.Repr(first.Attributes)}");

        var got = await RefusedWith(() => Mark("#r", "departed"), answer => $"expected a refused update, got {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"begins_with on the List attribute answered {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = Item(("trip", S("loop-12")), ("stops", stops), ("state", S("boarding")));
        Ensure(Py.Equal(stored, expected), $"after the failed condition the item is {Py.Repr(stored)}, not {Py.Repr(expected)}");
    }
}
