// Translated from behavioral/dynamodb/check_update_list_append_number_set_as_second_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-list-append-number-set-as-second-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateListAppendNumberSetAsSecondOperandRejected
{
    private const string Check = "update-list-append-number-set-as-second-operand-rejected";

    /// <summary>
    /// list_append refuses a Number Set stored attribute in its second operand position, writing
    /// nothing to the target, while the same call with a List attribute there prepends as documented.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-list-append-number-set-as-second-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lappns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitBudget(ctx) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: (int)WaitBudget(ctx));

        var key = Item(("pk", S("basket")));
        var stored = Item(
            ("pk", S("basket")),
            ("scores", NS("4", "9")),
            ("trail", L(N("4"), N("9"))));
        await ddb.PutItemAsync(table, stored);
        var head = Item((":head", L(N("1"))));

        // Legal neighbour: the List attribute in the same operand position prepends the literal.
        var joined = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET joined = list_append(:head, trail)",
            ExpressionAttributeValues = head,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        var wantJoined = L(N("1"), N("4"), N("9"));
        Ensure(
            Py.Equal(joined, Item(("joined", wantJoined))),
            $"list_append(:head, trail) returned {Py.Repr(joined)}, expected joined={Py.Repr(wantJoined)}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET merged = list_append(:head, scores)",
                ExpressionAttributeValues = head,
            }),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"list_append(:head, scores) with scores stored as NS answered {Py.Repr((code, message))}, " +
            $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(!item.ContainsKey("merged"), $"the refused update still wrote merged={Py.Repr(item.GetValueOrDefault("merged"))}");
        Ensure(
            Py.Equal(Sorted(item["scores"].NS), new List<string> { "4", "9" }),
            $"the Number Set changed to {Py.Repr(item["scores"])} after the refused update");
        Ensure(
            Py.Equal(item["trail"], stored["trail"]) && Py.Equal(item["joined"], wantJoined),
            $"the list attributes read back as trail={Py.Repr(item["trail"])} joined={Py.Repr(item.GetValueOrDefault("joined"))}");
    }
}
