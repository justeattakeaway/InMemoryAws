// Translated from behavioral/dynamodb/check_update_item_condition_begins_with_list_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-begins-with-list-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBeginsWithListOperandRejected
{
    private const string Check = "update-item-condition-begins-with-list-operand-rejected";

    /// <summary>
    /// begins_with refuses a List operand even when the path names a stored list, and writes
    /// nothing; a String operand on that list's first element is accepted and applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-begins-with-list-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwlist-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("k", S("steps")));
        var steps = L(S("checkout-cart"), S("pay"));
        await ddb.PutItemAsync(table, Item(("k", S("steps")), ("steps", steps)));

        Task<UpdateItemResponse> Mark(string path, AttributeValue operand, string note) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #note = :note",
            ConditionExpression = $"begins_with({path}, :pre)",
            ExpressionAttributeNames = Names(("#s", "steps"), ("#note", "note")),
            ExpressionAttributeValues = Item((":pre", operand), (":note", S(note))),
        });

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        var got = (await Refusal(
            () => Mark("#s", L(S("checkout-cart")), "list-prefix"),
            answer => $"expected a refusal, but the call succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
                "operator or function; operator or function: begins_with, operand type: L")),
            $"begins_with with a List operand answered {Py.Repr(got)}");
        var untouched = await Read();
        Ensure(
            Py.Equal(untouched, Item(("k", S("steps")), ("steps", steps))),
            $"the refused update changed the item to {Py.Repr(untouched)}");

        // The legal neighbour: a String prefix of the list's first element, addressed by index.
        await Mark("#s[0]", S("checkout"), "element-prefix");
        var applied = await Read();
        Ensure(
            Py.Equal(applied, Item(("k", S("steps")), ("steps", steps), ("note", S("element-prefix")))),
            $"a matching prefix on steps[0] left the item as {Py.Repr(applied)}");
    }
}
