// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_false_bool_set_once_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-false-bool-set-once-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnFalseBoolSetOnceRejected
{
    private const string Check = "update-item-attribute-not-exists-on-false-bool-set-once-rejected";

    /// <summary>
    /// A Boolean attribute stored as false still exists, so a set-once UpdateItem guarded by
    /// attribute_not_exists is refused; on a new key it creates the item, and a repeat is refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-false-bool-set-once-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-boolne-");
        await ddb.CreateKeyedTable(table, "device", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        Task<UpdateItemResponse> EnrollOnce(Dictionary<string, AttributeValue> key) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #e = :yes",
            ConditionExpression = "attribute_not_exists(#e)",
            ExpressionAttributeNames = Names(("#e", "enrolled")),
            ExpressionAttributeValues = Item((":yes", Bool(true))),
            ReturnValues = ReturnValue.ALL_NEW,
        });

        async Task<(string? Code, string? Message)> CodeAndMessageOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"expected a refusal, the call returned {answer}")).CodeAndMessage();

        var optedOut = Item(("device", S("sensor-off")));
        await ddb.PutItemAsync(table, Item(("device", S("sensor-off")), ("enrolled", Bool(false))));
        var got = await CodeAndMessageOf(() => EnrollOnce(optedOut));
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_not_exists on a stored false Boolean answered {Py.Repr(got)}");
        var still = await ddb.ConsistentItem(table, optedOut);
        Ensure(
            Py.Equal(still, Item(("device", S("sensor-off")), ("enrolled", Bool(false)))),
            $"after the refused set-once update the item read back as {Py.Repr(still)}");

        var fresh = Item(("device", S("sensor-new")));
        var created = (await EnrollOnce(fresh)).Attributes;
        Ensure(
            Py.Equal(created, Item(("device", S("sensor-new")), ("enrolled", Bool(true)))),
            $"set-once update on a new key returned {Py.Repr(created)}");
        var repeat = await CodeAndMessageOf(() => EnrollOnce(fresh));
        Ensure(
            Py.Equal(repeat, ConditionFailed),
            $"repeating the set-once update on the key it created answered {Py.Repr(repeat)}");
        var stored = await ddb.ConsistentItem(table, fresh);
        Ensure(
            Py.Equal(stored, Item(("device", S("sensor-new")), ("enrolled", Bool(true)))),
            $"the item the set-once update created read back as {Py.Repr(stored)}");
    }
}
