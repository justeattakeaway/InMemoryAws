// Translated from behavioral/dynamodb/check_update_set_arithmetic_on_number_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-arithmetic-on-number-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetArithmeticOnNumberSetRejected
{
    private const string Check = "update-set-arithmetic-on-number-set-rejected";

    private const string WrongType = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// SET arithmetic is refused at update time when its path holds a Number Set, for + and -, and
    /// the set is untouched; ADD still unions into it, and arithmetic works once it holds a Number.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-arithmetic-on-number-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tbl = FidelityContext.UniqueName("sim2real-ns-math-");
        await ddb.CreateKeyedTable(tbl, "acct", Check);
        ctx.OnCleanup(() => DropTable(ddb, tbl, waitMaxAttempts: MaxAttempts(ctx))());
        await ddb.WaitForTableExists(tbl, delaySeconds: 2, maxAttempts: MaxAttempts(ctx));

        var key = Item(("acct", S("ledger-a")));
        await ddb.PutItemAsync(tbl, Item(("acct", S("ledger-a")), ("balance", N("100")), ("codes", NS("3", "7"))));
        var five = Item((":d", N("5")));

        // Legal neighbour: the same arithmetic on a Number attribute.
        var ok = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tbl,
            Key = key,
            UpdateExpression = "SET balance = balance - :d",
            ExpressionAttributeValues = five,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(ok.Attributes, Item(("balance", N("95")))),
            $"100 - 5 returned {Py.Repr(ok.Attributes)}, expected balance 95");

        var expected = ("ValidationException", WrongType);
        foreach (var expr in new[] { "SET codes = codes + :d", "SET codes = codes - :d", "SET balance = codes + :d" })
        {
            var refused = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = tbl,
                    Key = key,
                    UpdateExpression = expr,
                    ExpressionAttributeValues = five,
                }),
                answer => $"the update should have been refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(refused, expected),
                $"{Py.Repr(expr)} with codes a Number Set answered {Py.Repr(refused)}, expected " +
                $"{Py.Repr(expected)}");
        }

        // A Number Set value operand is refused by the parser, naming the operator.
        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = tbl,
                Key = key,
                UpdateExpression = "SET balance = balance + :set",
                ExpressionAttributeValues = Item((":set", NS("5"))),
            }),
            answer => $"the update should have been refused but returned {answer}")).CodeAndMessage();
        const string parsed = "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: +, operand type: NS";
        Ensure(
            Py.Equal(got, ("ValidationException", parsed)),
            $"a Number Set value operand answered {Py.Repr(got)}, expected {Py.Repr(("ValidationException", parsed))}");

        var item = (await ddb.ConsistentItem(tbl, key))!;
        Ensure(
            Py.Equal(item.GetValueOrDefault("balance"), N("95")) && item.GetValueOrDefault("codes")?.NS is { } codes
                && Py.Equal(Sorted(codes), new[] { "3", "7" }),
            $"refused updates changed the item: balance={Py.Repr(item.GetValueOrDefault("balance"))} " +
            $"codes={Py.Repr(item.GetValueOrDefault("codes"))}, expected 95 and {{3, 7}}");

        // ADD is the operation that grows a Number Set.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tbl,
            Key = key,
            UpdateExpression = "ADD codes :more",
            ExpressionAttributeValues = Item((":more", NS("5"))),
        });
        item = (await ddb.ConsistentItem(tbl, key))!;
        Ensure(
            item.GetValueOrDefault("codes")?.NS is { } grown && Py.Equal(Sorted(grown), new[] { "3", "5", "7" }),
            $"ADD of {{5}} left codes {Py.Repr(item.GetValueOrDefault("codes"))}, expected {{3, 5, 7}}");

        // Restore: once codes holds a Number, the refused expression applies.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tbl,
            Key = key,
            UpdateExpression = "SET codes = :n",
            ExpressionAttributeValues = Item((":n", N("12"))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tbl,
            Key = key,
            UpdateExpression = "SET codes = codes + :d",
            ExpressionAttributeValues = five,
        });
        item = (await ddb.ConsistentItem(tbl, key))!;
        Ensure(
            Py.Equal(item.GetValueOrDefault("codes"), N("17")),
            $"12 + 5 on codes left {Py.Repr(item.GetValueOrDefault("codes"))}, expected {{'N': '17'}}");
    }

    /// <summary>The check's <c>_max_attempts</c>: 2 s waiter polls within the time left, at least 15.</summary>
    private static int MaxAttempts(FidelityContext ctx) => Math.Max(15, (int)((ctx.TimeLeftSeconds - 30.0) / 2));
}
