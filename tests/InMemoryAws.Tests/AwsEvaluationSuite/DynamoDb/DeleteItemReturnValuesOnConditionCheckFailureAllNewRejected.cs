// Translated from behavioral/dynamodb/check_delete_item_return_values_on_condition_check_failure_all_new_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-return-values-on-condition-check-failure-all-new-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemReturnValuesOnConditionCheckFailureAllNewRejected
{
    private const string Check = "delete-item-return-values-on-condition-check-failure-all-new-rejected";

    /// <summary>
    /// DeleteItem refuses ReturnValuesOnConditionCheckFailure 'ALL_NEW' (valid only for ReturnValues)
    /// before evaluating a true condition, so the item survives; ALL_OLD returns it on a failed check.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-return-values-on-condition-check-failure-all-new-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rvoccf-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("pk", S("order-7")));
        Dictionary<string, AttributeValue> Stored() => Item(("pk", S("order-7")), ("state", S("open")), ("rev", N("3")));
        await ddb.PutItemAsync(table, Stored());

        DeleteItemRequest Delete(string placeholder, string state, ReturnValuesOnConditionCheckFailure onFailure) => new()
        {
            TableName = table,
            Key = key,
            ConditionExpression = $"#s = {placeholder}",
            ExpressionAttributeNames = Names(("#s", "state")),
            ExpressionAttributeValues = Item((placeholder, S(state))),
            ReturnValuesOnConditionCheckFailure = onFailure,
        };

        var refused = await Refusal(
            () => ddb.DeleteItemAsync(Delete(":open", "open", new ReturnValuesOnConditionCheckFailure("ALL_NEW"))),
            answer => $"the call was accepted, answering {answer}");
        var want = (
            "ValidationException",
            "1 validation error detected: Value 'ALL_NEW' at 'returnValuesOnConditionCheckFailure' " +
            "failed to satisfy constraint: Member must satisfy enum value set: [ALL_OLD, NONE]");
        Ensure(refused.CodeAndMessage() == want, $"DeleteItem answered {Py.Repr(refused.CodeAndMessage())}, expected {Py.Repr(want)}");

        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, Stored()), $"the refused delete changed the item: now {Py.Repr(kept)}, was {Py.Repr(Stored())}");

        var failed = await Refusal(
            () => ddb.DeleteItemAsync(Delete(":closed", "closed", ReturnValuesOnConditionCheckFailure.ALL_OLD)),
            answer => $"the call was accepted, answering {answer}");
        Ensure(failed.CodeAndMessage() == ConditionFailed, $"a false condition answered {Py.Repr(failed.CodeAndMessage())}");
        Ensure(
            Py.Equal(failed.OldItem(), Stored()),
            $"ALL_OLD on a failed check returned {Py.Repr(failed.OldItem())}, expected the stored item");

        var done = await ddb.DeleteItemAsync(Delete(":open", "open", ReturnValuesOnConditionCheckFailure.NONE));
        Ensure(done.Attributes is not { Count: > 0 }, $"a plain delete returned attributes: {Py.Repr(done.Attributes)}");
        var gone = await ddb.ConsistentItem(table, key);
        Ensure(gone is null, $"the item is still readable after its delete: {Py.Repr(gone)}");
    }
}
