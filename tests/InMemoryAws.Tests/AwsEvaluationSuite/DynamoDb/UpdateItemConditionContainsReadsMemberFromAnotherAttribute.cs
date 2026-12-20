// Translated from behavioral/dynamodb/check_update_item_condition_contains_reads_member_from_another_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-reads-member-from-another-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsReadsMemberFromAnotherAttribute
{
    private const string Check = "update-item-condition-contains-reads-member-from-another-attribute";

    /// <summary>
    /// contains(set, path) looks up the member named by another attribute of the item: the grant
    /// applies while that String is in the String Set and fails its condition once it is not.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-reads-member-from-another-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ctpath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("member-5")));
        await ddb.PutItemAsync(table, Item(("id", S("member-5")), ("allowed", SS("gold", "silver")), ("tier", S("silver")), ("grants", N("0"))));

        Task<UpdateItemResponse> Grant() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #g = #g + :one",
            ConditionExpression = "contains(#allowed, #tier)",
            ExpressionAttributeNames = Names(("#g", "grants"), ("#allowed", "allowed"), ("#tier", "tier")),
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var granted = await Grant();
        Ensure(
            Py.Equal(granted.Attributes, Item(("grants", N("1")))),
            $"contains(allowed, tier) with tier 'silver' returned {Py.Repr(granted.Attributes)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #tier = :t",
            ExpressionAttributeNames = Names(("#tier", "tier")),
            ExpressionAttributeValues = Item((":t", S("bronze"))),
        });
        var got = await RefusedWith(Grant, answer => $"the guarded update went through: {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"contains(allowed, tier) with tier 'bronze' answered {Py.Repr(got)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["grants"], N("1")) && Py.Equal(item["tier"], S("bronze")),
            $"after the failed grant the item reads {Py.Repr(item)}");
        Ensure(
            Py.Equal(Sorted(item["allowed"].SS), new[] { "gold", "silver" }),
            $"the allowed set changed to {Py.Repr(item["allowed"])}");
    }
}
