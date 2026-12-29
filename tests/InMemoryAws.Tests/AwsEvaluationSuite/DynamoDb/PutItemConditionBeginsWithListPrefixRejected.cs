// Translated from behavioral/dynamodb/check_put_item_condition_begins_with_list_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-condition-begins-with-list-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemConditionBeginsWithListPrefixRejected
{
    private const string Check = "put-item-condition-begins-with-list-prefix-rejected";

    /// <summary>
    /// PutItem refuses a ConditionExpression whose begins_with prefix is a List with
    /// ValidationException and keeps the stored item, while a String prefix replaces it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ConditionExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-condition-begins-with-list-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-putbw-");
        await ddb.CreateKeyedTable(table, "code", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("code", S("parcel-512")));
        var original = key.Plus(("route", S("north-dock-7")), ("rev", N("1")));
        await ddb.PutItemAsync(table, original);
        var replacement = key.Plus(("route", S("north-dock-9")), ("rev", N("2")));

        Task<PutItemResponse> Replace(AttributeValue prefix) =>
            ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = replacement,
                ConditionExpression = "begins_with(#r, :p)",
                ExpressionAttributeNames = Names(("#r", "route")),
                ExpressionAttributeValues = Item((":p", prefix)),
            });

        var got = (await Refusal(
            () => Replace(L(S("north"))),
            reply => $"PutItem was expected to be refused but returned {reply}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Invalid ConditionExpression: " +
                "Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: L"),
            $"a List prefix in a PutItem condition answered {Py.Repr(got)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, original), $"the refused PutItem changed the item to {Py.Repr(kept)}");

        // The legal neighbour: a String prefix the stored route starts with lets the put replace it.
        await Replace(S("north"));
        var stored = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(stored, replacement), $"the String-prefix PutItem left the item as {Py.Repr(stored)}");
    }
}
