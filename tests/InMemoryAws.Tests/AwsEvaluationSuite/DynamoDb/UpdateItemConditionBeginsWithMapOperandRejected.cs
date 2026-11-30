// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_map_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-map-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithMapOperandRejected
{
    private const string Check = "update-item-condition-begins-with-map-operand-rejected";

    /// <summary>
    /// UpdateItem refuses begins_with whose prefix operand is a Map with ValidationException and
    /// writes nothing, while the same condition with a String prefix is evaluated and applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-map-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwmap-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("widget-7")));
        await ddb.PutItemAsync(table, Item(("sku", S("widget-7")), ("label", S("crimson-lamp")), ("stock", N("4"))));

        UpdateItemRequest Update(AttributeValue prefix) => new()
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #qty = :n",
            ConditionExpression = "begins_with(#lbl, :pre)",
            ExpressionAttributeNames = Names(("#qty", "stock"), ("#lbl", "label")),
            ExpressionAttributeValues = Item((":n", N("9")), (":pre", prefix)),
        };

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(Update(M(("head", S("crimson"))))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException",
                "1 validation error detected: Invalid ConditionExpression: " +
                "Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: M")),
            $"a Map prefix operand to begins_with answered {Py.Repr(got)}");

        var afterRefusal = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterRefusal["stock"], N("4")),
            $"the refused update still changed stock: {Py.Repr(afterRefusal["stock"])}, expected N 4");

        // The legal neighbour: the same function and path with a String prefix the item matches.
        await ddb.UpdateItemAsync(Update(S("crimson")));
        var applied = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(applied["stock"], N("9")),
            $"a String prefix that matches did not apply the update: stock is {Py.Repr(applied["stock"])}");
    }
}
