// Translated from behavioral/dynamodb/check_update_item_set_arithmetic_with_stored_boolean_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-arithmetic-with-stored-boolean-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetArithmeticWithStoredBooleanOperandRejected
{
    private const string Check = "update-item-set-arithmetic-with-stored-boolean-operand-rejected";

    private static readonly (string, string) NotNumeric = ("ValidationException", IncorrectOperandType);

    /// <summary>
    /// SET + or - with a stored Boolean on either side is refused as a wrong-type operand and
    /// leaves the item as it was, while the same arithmetic on a stored Number applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-arithmetic-with-stored-boolean-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-boolmath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("flagged-row")));
        var original = Item(("id", S("flagged-row")), ("enabled", Bool(true)), ("visits", N("41")));
        await ddb.PutItemAsync(table, original);
        var one = Item((":one", N("1")));

        Func<Task<UpdateItemResponse>> SetExpr(string expr) => () => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expr,
            ExpressionAttributeValues = one,
        });

        async Task<Dictionary<string, AttributeValue>> Current() => await ddb.ConsistentItem(table, key) ?? [];

        static async Task<(string?, string?)> RejectionOf(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"UpdateItem was accepted with {answer}")).CodeAndMessage();

        var got = await RejectionOf(SetExpr("SET enabled = enabled + :one"));
        Ensure(Py.Equal(got, NotNumeric), $"stored BOOL + number answered {Py.Repr(got)}");

        got = await RejectionOf(SetExpr("SET visits = :one - enabled"));
        Ensure(Py.Equal(got, NotNumeric), $"number - stored BOOL answered {Py.Repr(got)}");

        got = await RejectionOf(SetExpr("SET visits = visits + :one, enabled = enabled - :one"));
        Ensure(Py.Equal(got, NotNumeric), $"a valid + beside a BOOL - answered {Py.Repr(got)}");

        var item = await Current();
        Ensure(Py.Equal(item, original), $"refused arithmetic changed the item to {Py.Repr(item)}");

        // Legal neighbour: the identical + and - arithmetic on the stored Number applies.
        await SetExpr("SET visits = visits + :one")();
        item = await Current();
        Ensure(Py.Equal(item["visits"], N("42")), $"visits + 1 read back as {Py.Repr(item.GetValueOrDefault("visits"))}");
        Ensure(Py.Equal(item["enabled"], Bool(true)), $"enabled changed to {Py.Repr(item.GetValueOrDefault("enabled"))}");

        await SetExpr("SET visits = visits - :one")();
        item = await Current();
        Ensure(Py.Equal(item["visits"], N("41")), $"visits - 1 read back as {Py.Repr(item.GetValueOrDefault("visits"))}");
        Ensure(Py.Equal(item["enabled"], Bool(true)), $"enabled changed to {Py.Repr(item.GetValueOrDefault("enabled"))}");
    }
}
