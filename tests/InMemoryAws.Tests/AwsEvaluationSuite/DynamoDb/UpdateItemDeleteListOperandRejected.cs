// Translated from behavioral/dynamodb/check_update_item_delete_list_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-list-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteListOperandRejected
{
    private const string Check = "update-item-delete-list-operand-rejected";

    private static readonly (string, string) ListOperand = (
        "ValidationException",
        "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
        "operator or function; operator: DELETE, operand type: LIST, typeSet: ALLOWED_FOR_DELETE_OPERAND");

    private static readonly (string, string) StoredList = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// UpdateItem DELETE takes only a set: a list operand is refused, as is a set aimed at a stored
    /// list, and neither changes the item; a same-typed set operand removes exactly its members.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-list-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-behav-ddb-del-list-");
        await ddb.CreateKeyedTable(name, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, name));
        await ddb.UntilActive(name, Math.Max(30.0, ctx.TimeLeftSeconds - 60.0), _ => $"table {name} never reached ACTIVE");

        var key = Item(("sku", S("lamp-31")));
        string[] finishes = ["brass", "chrome", "matte"];
        AttributeValue[] trail = [S("brass"), S("chrome")];
        await ddb.PutItemAsync(name, Item(("sku", S("lamp-31")), ("finishes", SS(finishes)), ("trail", L(trail))));

        async Task<Dictionary<string, AttributeValue>> Fetch() => (await ddb.ConsistentItem(name, key))!;

        async Task<(string? Code, string? Message)> RefusedWith(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, reply => $"expected a refusal, got a successful reply {reply}")).CodeAndMessage();

        var got = await RefusedWith(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "DELETE finishes :gone",
            ExpressionAttributeValues = Item((":gone", L(S("brass")))),
        }));
        Ensure(Py.Equal(got, ListOperand), $"DELETE with a list operand answered {Py.Repr(got)}");

        got = await RefusedWith(() => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "DELETE trail :gone",
            ExpressionAttributeValues = Item((":gone", SS("brass"))),
        }));
        Ensure(Py.Equal(got, StoredList), $"DELETE of a string set from a stored list answered {Py.Repr(got)}");

        var item = await Fetch();
        Ensure(
            Py.Equal(Sorted(item["finishes"].SS), finishes) && Py.Equal(item["trail"], L(trail)),
            $"refused DELETEs changed the item to {Py.Repr(item)}");

        // The legal neighbour: a string-set operand against the stored string set.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = key,
            UpdateExpression = "DELETE finishes :gone",
            ExpressionAttributeValues = Item((":gone", SS("brass", "absent-finish"))),
        });
        item = await Fetch();
        Ensure(
            Py.Equal(Sorted(item["finishes"].SS), new[] { "chrome", "matte" }),
            $"DELETE of a string set left finishes {Py.Repr(item["finishes"])}, expected chrome and matte");
        Ensure(Py.Equal(item["trail"], L(trail)), $"the set DELETE touched the list: {Py.Repr(item["trail"])}");
    }
}
