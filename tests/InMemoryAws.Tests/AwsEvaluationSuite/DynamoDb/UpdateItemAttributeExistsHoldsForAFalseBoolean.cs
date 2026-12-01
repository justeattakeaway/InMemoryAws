// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_for_a_false_boolean.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-for-a-false-boolean</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsForAFalseBoolean
{
    private const string Check = "update-item-attribute-exists-holds-for-a-false-boolean";

    /// <summary>
    /// attribute_exists is true for a BOOL attribute holding false: existence, not truthiness, so
    /// the guarded update applies, while the same guard on an absent name refuses and changes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-for-a-false-boolean")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-boolexists-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never reached ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("switch-1")));
        await ddb.PutItemAsync(table, Item(("id", S("switch-1")), ("enabled", Bool(false)), ("rev", N("1"))));

        var applied = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #rev = #rev + :one",
            ConditionExpression = "attribute_exists(#flag)",
            ExpressionAttributeNames = Names(("#rev", "rev"), ("#flag", "enabled")),
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(applied.Attributes, Item(("rev", N("2")))),
            $"attribute_exists on a BOOL false attribute returned {Py.Repr(applied.Attributes)}, " +
            "expected the update to apply with rev 2");

        var refused = await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #rev = #rev + :one",
                ConditionExpression = "attribute_exists(#flag)",
                ExpressionAttributeNames = Names(("#rev", "rev"), ("#flag", "archived")),
                ExpressionAttributeValues = Item((":one", N("1"))),
                ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
            }),
            answer => $"the conditional update was applied, but should be refused: {answer}");
        Ensure(
            Py.Equal(refused.CodeAndMessage(), ConditionFailed),
            $"attribute_exists on an absent attribute gave {Py.Repr(refused.CodeAndMessage())}, expected {Py.Repr(ConditionFailed)}");
        var expectedOld = Item(("id", S("switch-1")), ("enabled", Bool(false)), ("rev", N("2")));
        Ensure(
            Py.Equal(refused.OldItem(), expectedOld),
            $"the refusal returned old item {Py.Repr(refused.OldItem())}, expected {Py.Repr(expectedOld)}");

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(stored, expectedOld),
            $"after one applied and one refused update the item reads {Py.Repr(stored)}, " +
            $"expected {Py.Repr(expectedOld)}");
    }
}
