// Translated from behavioral/dynamodb/check_update_item_attribute_exists_number_set_until_last_element_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-number-set-until-last-element-deleted</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsNumberSetUntilLastElementDeleted
{
    private const string Check = "update-item-attribute-exists-number-set-until-last-element-deleted";

    /// <summary>
    /// attribute_exists is true for a Number Set attribute; deleting its last element removes the
    /// attribute, after which attribute_exists refuses the write and attribute_not_exists allows it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-number-set-until-last-element-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-exns-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("k", S("sensor-4")));
        await ddb.PutItemAsync(table, Item(("k", S("sensor-4")), ("readings", NS("3", "11")), ("rev", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Guarded(string condition, string update, Dictionary<string, AttributeValue> values) =>
            (await ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = update,
                ConditionExpression = condition,
                ExpressionAttributeNames = Names(("#r", "readings")),
                ExpressionAttributeValues = values,
                ReturnValues = ReturnValue.ALL_NEW,
            })).Attributes;

        Dictionary<string, AttributeValue> One() => Item((":one", N("1")));

        var first = await Guarded("attribute_exists(#r)", "SET rev = rev + :one", One());
        Ensure(Py.Equal(first["rev"], N("1")), $"attribute_exists on a Number Set did not apply: {Py.Repr(first)}");
        var byValue = first["readings"].NS.OrderBy(n => int.Parse(n, CultureInfo.InvariantCulture)).ToList();
        Ensure(Py.Equal(byValue, new[] { "3", "11" }), $"the set changed: {Py.Repr(first)}");

        var emptied = await Guarded(
            "attribute_exists(#r)",
            "DELETE #r :both SET rev = rev + :one",
            Item((":both", NS("11", "3")), (":one", N("1"))));
        Ensure(!emptied.ContainsKey("readings"), $"deleting every element left the attribute: {Py.Repr(emptied)}");
        Ensure(Py.Equal(emptied["rev"], N("2")), $"the emptying update did not apply: {Py.Repr(emptied)}");

        var refused = (await Refusal(
            () => Guarded("attribute_exists(#r)", "SET rev = rev + :one", One()),
            answer => $"the write succeeded although its condition should be false: {answer}")).CodeAndMessage();
        Ensure(Py.Equal(refused, ConditionFailed), $"attribute_exists on the removed Number Set gave {Py.Repr(refused)}");
        var stored = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(stored, Item(("k", S("sensor-4")), ("rev", N("2")))),
            $"after the refused write the item is {Py.Repr(stored)}");

        var regrown = await Guarded(
            "attribute_not_exists(#r)",
            "ADD #r :seed SET rev = rev + :one",
            Item((":seed", NS("7")), (":one", N("1"))));
        Ensure(
            Py.Equal(regrown, Item(("k", S("sensor-4")), ("readings", NS("7")), ("rev", N("3")))),
            $"attribute_not_exists on the removed set did not apply: {Py.Repr(regrown)}");
    }
}
