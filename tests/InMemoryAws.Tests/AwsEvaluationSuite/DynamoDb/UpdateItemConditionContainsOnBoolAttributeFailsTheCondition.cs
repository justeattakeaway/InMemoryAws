// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_bool_attribute_fails_the_condition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-bool-attribute-fails-the-condition</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnBoolAttributeFailsTheCondition
{
    private const string Check = "update-item-condition-contains-on-bool-attribute-fails-the-condition";

    private const string Failed = "The conditional request failed";

    /// <summary>
    /// contains() over a stored Boolean is accepted but never true, for a Boolean or a String
    /// operand, so the update fails its condition and writes nothing; NOT contains() over it, and
    /// contains() of true over a List holding true, both apply.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-bool-attribute-fails-the-condition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);
        var key = Item(("pk", S("gate")));
        var original = Item(("pk", S("gate")), ("open", Bool(true)), ("history", L(Bool(true), S("shut"))));
        await ddb.PutItemAsync(table, original);

        foreach (var operand in new[] { Bool(true), S("true") })
        {
            var exc = await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "SET marker = :m",
                    ConditionExpression = "contains(#o, :probe)",
                    ExpressionAttributeNames = Names(("#o", "open")),
                    ExpressionAttributeValues = Item((":m", S("written")), (":probe", operand)),
                    ReturnValuesOnConditionCheckFailure = ReturnValuesOnConditionCheckFailure.ALL_OLD,
                }),
                answer => $"expected a refusal, the call succeeded: {answer}");
            var got = exc.CodeAndMessage();
            Ensure(
                Py.Equal(got, ("ConditionalCheckFailedException", Failed)),
                $"contains over a Boolean with operand {Py.Repr(operand)} must fail the condition; got {Py.Repr(got)}");
            Ensure(
                Py.Equal(exc.OldItem(), original),
                $"the failed condition must return the stored item; got {Py.Repr(exc.OldItem())}");
            var current = await ddb.ConsistentItem(table, key);
            Ensure(Py.Equal(current, original), $"a failed condition wrote to the item: {Py.Repr(current)}");
        }

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET negated = :m",
            ConditionExpression = "NOT contains(#o, :probe)",
            ExpressionAttributeNames = Names(("#o", "open")),
            ExpressionAttributeValues = Item((":m", S("written")), (":probe", Bool(true))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET listed = :m",
            ConditionExpression = "contains(history, :probe)",
            ExpressionAttributeValues = Item((":m", S("written")), (":probe", Bool(true))),
        });
        var now = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(original, StringComparer.Ordinal)
        {
            ["negated"] = S("written"),
            ["listed"] = S("written"),
        };
        Ensure(
            Py.Equal(now, expected),
            $"NOT contains over the Boolean and contains over the List must both apply: {Py.Repr(now)}");
    }

    /// <summary>The check's <c>_make_table</c>: the table, its cleanup, and the <c>table_exists</c> wait.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-has-bool-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        return name;
    }
}
