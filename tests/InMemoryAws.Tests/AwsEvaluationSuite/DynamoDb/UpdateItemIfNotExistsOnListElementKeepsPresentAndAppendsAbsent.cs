// Translated from behavioral/dynamodb/check_update_item_if_not_exists_on_list_element_keeps_present_and_appends_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-on-list-element-keeps-present-and-appends-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsOnListElementKeepsPresentAndAppendsAbsent
{
    private const string Check = "update-item-if-not-exists-on-list-element-keeps-present-and-appends-absent";

    /// <summary>
    /// if_not_exists on a list-index path keeps an element that is there and, for an index past the
    /// end, evaluates to the fallback, which SET then appends after the last element.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-on-list-element-keeps-present-and-appends-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ineidx-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        double WaitLimit() => Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 45.0));
        ctx.OnCleanup(() => DropTableWithin(ddb, table, WaitLimit())());
        await ddb.UntilActive(table, WaitLimit(), status => $"{Py.Repr(table)} was {Py.Repr(status)} at the end of its wait", intervalSeconds: 1.0);

        var key = Item(("pk", S("queue-9")));
        await ddb.PutItemAsync(table, Item(("pk", S("queue-9")), ("seats", L(S("ada"), S("bo")))));
        var spare = Item((":spare", S("cy")));

        var kept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET seats[0] = if_not_exists(seats[0], :spare)",
            ExpressionAttributeValues = spare,
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(kept["seats"], L(S("ada"), S("bo"))),
            $"if_not_exists on the present element seats[0] rewrote seats to {Py.Repr(kept["seats"])}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET seats[6] = if_not_exists(seats[6], :spare)",
            ExpressionAttributeValues = spare,
        });
        var item = await ddb.ConsistentItem(table, key);
        var want = L(S("ada"), S("bo"), S("cy"));
        Ensure(
            Py.Equal(item, Item(("pk", S("queue-9")), ("seats", want))),
            $"the absent element seats[6] should take the fallback at the end; the item is {Py.Repr(item)}");
    }
}
