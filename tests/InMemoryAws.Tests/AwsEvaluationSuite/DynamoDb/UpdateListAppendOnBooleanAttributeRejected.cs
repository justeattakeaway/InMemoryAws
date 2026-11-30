// Translated from behavioral/dynamodb/check_update_list_append_on_boolean_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-on-boolean-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendOnBooleanAttributeRejected
{
    private const string Check = "update-list-append-on-boolean-attribute-rejected";

    /// <summary>
    /// list_append over a stored Boolean attribute is refused and the Boolean keeps its value,
    /// while list_append over a stored List in the same item appends.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-on-boolean-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lappbool-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitBudget(ctx) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: (int)WaitBudget(ctx));

        var key = Item(("pk", S("switch")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("switch")),
            ("enabled", Bool(true)),
            ("flips", L(S("on")))));
        var tail = Item((":tail", L(S("off"))));

        // Legal neighbour: the identical expression over a List attribute appends.
        var grown = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET flips = list_append(flips, :tail)",
            ExpressionAttributeValues = tail,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        var wantFlips = L(S("on"), S("off"));
        Ensure(
            Py.Equal(grown, Item(("flips", wantFlips))),
            $"list_append(flips, :tail) returned {Py.Repr(grown)}, expected flips={Py.Repr(wantFlips)}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET enabled = list_append(enabled, :tail)",
                ExpressionAttributeValues = tail,
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"list_append(enabled, :tail) with enabled stored as BOOL answered {Py.Repr((code, message))}, " +
            $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["enabled"], Bool(true)),
            $"the Boolean reads back as {Py.Repr(item["enabled"])} after the refused update, expected True");
        Ensure(
            Py.Equal(item["flips"], wantFlips),
            $"the List reads back as {Py.Repr(item["flips"])}, expected {Py.Repr(wantFlips)}");
    }
}
