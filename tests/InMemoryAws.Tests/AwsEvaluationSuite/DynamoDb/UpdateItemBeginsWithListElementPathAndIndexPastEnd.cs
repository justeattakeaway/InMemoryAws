// Translated from behavioral/dynamodb/check_update_item_begins_with_list_element_path_and_index_past_end.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-list-element-path-and-index-past-end</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithListElementPathAndIndexPastEnd
{
    private const string Check = "update-item-begins-with-list-element-path-and-index-past-end";

    /// <summary>
    /// begins_with on a list element path reads that element: a prefix of element [1] applies the
    /// update, the same prefix at [0] or at an index past the list's end fails the condition.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.Attributes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-list-element-path-and-index-past-end")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwlist-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("route-4")));
        var stops = L(S("harbor-east"), S("mill-lane"), S("quarry"));
        await ddb.PutItemAsync(table, Item(("pk", S("route-4")), ("stops", stops), ("passes", N("0"))));

        Task<UpdateItemResponse> PassIf(int index) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #c :one",
            ConditionExpression = $"begins_with(#st[{index}], :pre)",
            ExpressionAttributeNames = Names(("#c", "passes"), ("#st", "stops")),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S("mill"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var applied = await PassIf(1);
        Ensure(
            Py.Equal(applied.Attributes, Item(("passes", N("1")))),
            $"begins_with(stops[1], 'mill') on 'mill-lane' returned {Py.Repr(applied.Attributes)}");

        var failed = ConditionFailed;
        foreach (var index in new[] { 0, 7 })
        {
            var got = await RefusedWith(() => PassIf(index), answer => $"the call should have been refused but was applied: {answer}");
            Ensure(Py.Equal(got, failed), $"begins_with(stops[{index}], 'mill') answered {Py.Repr(got)}, expected {Py.Repr(failed)}");
        }

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(item["passes"], N("1")), $"passes reads {Py.Repr(item["passes"])}; only the [1] update should apply");
        Ensure(Py.Equal(item["stops"], stops), $"the list changed to {Py.Repr(item["stops"])}, expected {Py.Repr(stops)}");
    }
}
