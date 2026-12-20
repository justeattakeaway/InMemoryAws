// Translated from behavioral/dynamodb/check_update_item_begins_with_on_string_set_attribute_fails_condition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-string-set-attribute-fails-condition</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnStringSetAttributeFailsCondition
{
    private const string Check = "update-item-begins-with-on-string-set-attribute-fails-condition";

    /// <summary>
    /// begins_with is false on a stored String Set even when every member has the prefix, so the
    /// update is refused and the item kept, while the same prefix on a String attribute applies it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-string-set-attribute-fails-condition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("batch-12")));
        var original = Item(("pk", S("batch-12")), ("lots", SS("lot-a", "lot-b")), ("lead", S("lot-a")), ("checks", N("0")));
        await ddb.PutItemAsync(table, original);

        Task<UpdateItemResponse> Mark(string path, ReturnValuesOnConditionCheckFailure? onFailure = null) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD #k :one",
            ConditionExpression = "begins_with(#p, :pre)",
            ExpressionAttributeNames = Names(("#k", "checks"), ("#p", path)),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", S("lot-"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
            ReturnValuesOnConditionCheckFailure = onFailure,
        });

        var refusal = await Refusal(() => Mark("lots", ReturnValuesOnConditionCheckFailure.ALL_OLD), answer => $"the call was expected to be refused but returned {answer}");
        var codeMessage = refusal.CodeAndMessage();
        var old = refusal.OldItem();
        Ensure(Py.Equal(codeMessage, ConditionFailed), $"begins_with on a String Set attribute answered {Py.Repr(codeMessage)}");
        Ensure(old is not null && Py.Equal(old["checks"], N("0")), $"the refusal carried the old item {Py.Repr(old)}");
        Ensure(Py.Equal(Sorted(old["lots"].SS), new[] { "lot-a", "lot-b" }), $"the refusal's old set was {Py.Repr(old["lots"])}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["checks"], N("0")), $"the refused update moved checks to {Py.Repr(stored["checks"])}");

        var applied = await Mark("lead");
        Ensure(
            Py.Equal(applied.Attributes, Item(("checks", N("1")))),
            $"begins_with(lead, 'lot-') on a String returned {Py.Repr(applied.Attributes)}");
        stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["checks"], N("1")), $"after the accepted update checks reads {Py.Repr(stored["checks"])}");
    }
}
