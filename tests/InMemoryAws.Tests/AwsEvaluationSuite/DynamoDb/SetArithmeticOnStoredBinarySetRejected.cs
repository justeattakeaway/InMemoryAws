// Translated from behavioral/dynamodb/check_set_arithmetic_on_stored_binary_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.set-arithmetic-on-stored-binary-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class SetArithmeticOnStoredBinarySetRejected
{
    private const string Check = "set-arithmetic-on-stored-binary-set-rejected";

    /// <summary>
    /// SET path + operand and path - operand on a stored binary set is refused as a type error,
    /// applies none of the update's actions, while the same arithmetic on a stored number applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.set-arithmetic-on-stored-binary-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsarith-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var key = Item(("sku", S("widget-7")));
        byte[][] digests = [[0x0a, 0x0b], [0xfe, 0x01, 0x7f]];
        await ddb.PutItemAsync(table, Item(("sku", S("widget-7")), ("digests", BS(digests)), ("stock", N("40"))));

        var grown = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stock = stock + :delta",
            ExpressionAttributeValues = Item((":delta", N("2"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(grown, Item(("stock", N("42")))), $"stock + 2 on a number gave {Py.Repr(grown)}");

        foreach (var op in new[] { "+", "-" })
        {
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = $"SET digests = digests {op} :delta, touched = :flag",
                    ExpressionAttributeValues = Item((":delta", N("2")), (":flag", Bool(true))),
                }),
                answer => $"the update was accepted, answer {answer}")).CodeAndMessage();
            Ensure(code == "ValidationException", $"digests {op} :delta gave code {Py.Repr(code)}");
            Ensure(message == IncorrectOperandType, $"digests {op} :delta gave message {Py.Repr(message)}");
        }

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(!stored.ContainsKey("touched"), $"a refused update still set touched: {Py.Repr(stored)}");
        Ensure(
            Py.Equal(SortedBytes(stored["digests"].BS), SortedBytes(digests)),
            $"refused arithmetic changed the binary set to {Py.Repr(stored["digests"])}");
        Ensure(Py.Equal(stored["stock"], N("42")), $"stock moved to {Py.Repr(stored["stock"])}");

        var shrunk = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stock = stock - :delta",
            ExpressionAttributeValues = Item((":delta", N("2"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(shrunk, Item(("stock", N("40")))), $"stock - 2 on a number gave {Py.Repr(shrunk)}");
    }
}
