// Translated from behavioral/dynamodb/check_transact_write_items_condition_check_in_with_101_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-condition-check-in-with-101-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsConditionCheckInWith101OperandsRejected
{
    private const string Check = "transact-write-items-condition-check-in-with-101-operands-rejected";

    private static readonly (string?, string?) TooMany = (
        "ValidationException",
        "Invalid ConditionExpression: " +
        "The IN operator is provided with too many operands; number of operands: 101");

    /// <summary>
    /// A TransactWriteItems ConditionCheck whose IN lists 101 operands refuses the whole request,
    /// so its Put stores nothing, while the same transaction with 100 operands commits the Put.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-condition-check-in-with-101-operands-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120, _ => "the table did not become ACTIVE within 120 s");
        await ddb.PutItemAsync(table, Item(("pk", S("account")), ("tier", S("gold"))));

        var got = (await Refusal(
            () => ddb.TransactWriteItemsAsync(Transaction(table, "receipt-a", 101)),
            answer => $"the request was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        Ensure(got == TooMany, $"a 101-operand IN in a ConditionCheck answered {Py.Repr(got)}, expected {Py.Repr(TooMany)}");
        var absent = await ddb.ConsistentItem(table, Item(("pk", S("receipt-a"))));
        Ensure(absent is null, $"the refused transaction still stored {Py.Repr(absent)}");

        await ddb.TransactWriteItemsAsync(Transaction(table, "receipt-b", 100));
        var stored = await ddb.ConsistentItem(table, Item(("pk", S("receipt-b"))));
        Ensure(
            Py.Equal(stored, Item(("pk", S("receipt-b")), ("amount", N("40")))),
            $"the 100-operand transaction stored {Py.Repr(stored)}, expected the receipt with amount 40");
        absent = await ddb.ConsistentItem(table, Item(("pk", S("receipt-a"))));
        Ensure(absent is null, $"the refused receipt appeared later as {Py.Repr(absent)}");
    }

    /// <summary>A Put of a new receipt guarded by a ConditionCheck whose IN has <paramref name="count"/> operands.</summary>
    private static TransactWriteItemsRequest Transaction(string table, string receipt, int count)
    {
        var values = Item((":t0", S("gold")));
        for (var i = 1; i < count; i++)
        {
            values[$":t{i}"] = S($"tier-{i}");
        }

        return new TransactWriteItemsRequest
        {
            TransactItems =
            [
                new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S(receipt)), ("amount", N("40"))) } },
                new TransactWriteItem
                {
                    ConditionCheck = new ConditionCheck
                    {
                        TableName = table,
                        Key = Item(("pk", S("account"))),
                        ConditionExpression = "tier IN (" + string.Join(",", values.Keys) + ")",
                        ExpressionAttributeValues = values,
                    },
                },
            ],
        };
    }
}
