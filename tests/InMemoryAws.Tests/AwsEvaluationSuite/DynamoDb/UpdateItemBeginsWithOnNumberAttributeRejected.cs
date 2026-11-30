// Translated from behavioral/dynamodb/check_update_item_begins_with_on_number_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-number-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnNumberAttributeRejected
{
    private const string Check = "update-item-begins-with-on-number-attribute-rejected";

    /// <summary>
    /// begins_with never matches a Number attribute: a String prefix of its digits fails the
    /// condition and a Number operand is a ValidationException, while the same prefix on a String applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-number-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwnum-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("acct", S("ledger-9")));
        var seeded = Item(("acct", S("ledger-9")), ("code_n", N("4815")), ("code_s", S("4815")), ("hits", N("0")));
        await ddb.PutItemAsync(table, seeded);

        Task<UpdateItemResponse> Tally(string attr, AttributeValue prefix) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "begins_with(#a, :pre)",
            ExpressionAttributeNames = Names(("#a", attr)),
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", prefix)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<(string? Code, string? Message)> RefusalOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();

        var control = await Tally("code_s", S("48"));
        Ensure(
            Py.Equal(control.Attributes, Item(("hits", N("1")))),
            $"the prefix on the String twin did not apply: {Py.Repr(control.Attributes)}");

        var got = await RefusalOf(() => Tally("code_n", S("48")));
        Ensure(Py.Equal(got, ConditionFailed), $"a String prefix against a Number attribute gave {Py.Repr(got)}");

        got = await RefusalOf(() => Tally("code_n", N("48")));
        Ensure(
            Py.Equal(got, (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: N")),
            $"a Number operand to begins_with gave {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(seeded, StringComparer.Ordinal) { ["hits"] = N("1") };
        Ensure(
            Py.Equal(stored, expected),
            $"after the refused writes the item is {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
