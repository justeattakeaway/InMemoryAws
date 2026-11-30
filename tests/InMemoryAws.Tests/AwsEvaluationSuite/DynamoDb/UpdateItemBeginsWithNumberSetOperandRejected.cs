// Translated from behavioral/dynamodb/check_update_item_begins_with_number_set_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-number-set-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithNumberSetOperandRejected
{
    private const string Check = "update-item-begins-with-number-set-operand-rejected";

    /// <summary>
    /// UpdateItem refuses begins_with whose operand is a Number Set and writes nothing; on a Number
    /// Set attribute with a String prefix the condition is false, and on a String it applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-number-set-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bwns-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("lamp-88")));
        await ddb.PutItemAsync(
            table,
            Item(
                ("sku", S("lamp-88")),
                ("code", S("120-blue")),
                ("sizes", NS("120", "140")),
                ("state", S("draft"))));

        Task<UpdateItemResponse> Publish(string path, AttributeValue prefix, string state) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #st = :s",
            ConditionExpression = "begins_with(#p, :pre)",
            ExpressionAttributeNames = Names(("#st", "state"), ("#p", path)),
            ExpressionAttributeValues = Item((":s", S(state)), (":pre", prefix)),
        });

        async Task<(string? Code, string? Message)> Failure(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"UpdateItem accepted the condition and returned {answer}")).CodeAndMessage();

        var setOperand = await Failure(() => Publish("code", NS("120"), "live"));
        Ensure(
            Py.Equal(setOperand, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
                "operator or function; operator or function: begins_with, operand type: NS")),
            $"begins_with with a Number Set operand gave {Py.Repr(setOperand)}");

        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(unchanged["state"], S("draft")),
            $"the refused update still wrote state {Py.Repr(unchanged["state"])}");

        var setAttribute = await Failure(() => Publish("sizes", S("120"), "live"));
        Ensure(
            Py.Equal(setAttribute, ConditionFailed),
            $"begins_with on a Number Set attribute with a String prefix gave {Py.Repr(setAttribute)}");

        await Publish("code", S("120"), "live");
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["state"], S("live")),
            $"begins_with(code, '120') on '120-blue' left state {Py.Repr(item["state"])}");
        Ensure(
            Py.Equal(Sorted(item["sizes"].NS), new[] { "120", "140" }),
            $"the Number Set read back as {Py.Repr(item["sizes"])}");
    }
}
