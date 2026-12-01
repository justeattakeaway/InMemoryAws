// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_number_set_rejected_until_members_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-number-set-rejected-until-members-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnNumberSetRejectedUntilMembersDeleted
{
    private const string Check = "update-item-attribute-not-exists-on-number-set-rejected-until-members-deleted";

    /// <summary>
    /// attribute_not_exists() on a stored Number Set fails an UpdateItem; once DELETE removes the
    /// set's last members the attribute is gone and the same guarded update applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-number-set-rejected-until-members-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-nsguard-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("sku", S("widget-9")));
        var seeded = Item(("sku", S("widget-9")), ("sizes", NS("38", "41.5")));
        await ddb.PutItemAsync(table, seeded);

        Task<UpdateItemResponse> Claim() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET claimed = :yes",
            ConditionExpression = "attribute_not_exists(sizes)",
            ExpressionAttributeValues = Item((":yes", Bool(true))),
        });

        async Task<Dictionary<string, AttributeValue>?> Look() => WithSortedSets(await ddb.ConsistentItem(table, key));

        var got = (await Refusal(Claim, answer => $"the guarded update went through: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a present Number Set answered {Py.Repr(got)}");
        var unchanged = await Look();
        Ensure(Py.Equal(unchanged, WithSortedSets(seeded)), $"the refused claim left the item as {Py.Repr(unchanged)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE sizes :drop",
            ExpressionAttributeValues = Item((":drop", NS("41.5", "38"))),
        });
        var emptied = await Look();
        Ensure(
            Py.Equal(emptied, key),
            $"deleting every member should remove the set attribute, the item reads {Py.Repr(emptied)}");

        await Claim();
        var claimed = await Look();
        Ensure(
            Py.Equal(claimed, Item(("sku", S("widget-9")), ("claimed", Bool(true)))),
            $"attribute_not_exists held after the set was emptied, yet the item reads {Py.Repr(claimed)}");
    }
}
