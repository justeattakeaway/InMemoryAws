// Translated from behavioral/dynamodb/check_transact_write_null_arithmetic_and_number_delete_cancel_whole_transaction.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-null-arithmetic-and-number-delete-cancel-whole-transaction</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteNullArithmeticAndNumberDeleteCancelWholeTransaction
{
    private const string Check = "transact-write-null-arithmetic-and-number-delete-cancel-whole-transaction";

    /// <summary>
    /// In TransactWriteItems an Update doing arithmetic on a NULL attribute, or a set DELETE on a
    /// Number attribute, cancels the transaction with a ValidationError reason at its own index and
    /// applies no member; the same transaction with type-correct updates commits every member.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-null-arithmetic-and-number-delete-cancel-whole-transaction")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txtype-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(ctx.TimeLeftSeconds / 4)));

        var target = Item(("id", S("typed")));
        var sibling = Item(("id", S("sibling")));
        await ddb.PutItemAsync(table, Item(("id", S("typed")), ("dial", Null()), ("count", N("4")), ("marks", NS("1", "2"))));

        List<TransactWriteItem> Members(string updateExpr, Dictionary<string, AttributeValue> values, Dictionary<string, string>? names) =>
        [
            new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("id", S("sibling")), ("note", S("written"))) } },
            new TransactWriteItem
            {
                Update = new Update
                {
                    TableName = table,
                    Key = target,
                    UpdateExpression = updateExpr,
                    ExpressionAttributeValues = values,
                    ExpressionAttributeNames = names,
                },
            },
        ];

        var badCases = new (string Expression, Dictionary<string, AttributeValue> Values, Dictionary<string, string>? Names)[]
        {
            ("SET dial = dial + :one", Item((":one", N("1"))), null),
            ("DELETE #c :gone", Item((":gone", NS("1"))), Names(("#c", "count"))),
        };
        foreach (var (expression, values, names) in badCases)
        {
            var members = Members(expression, values, names);
            var error = await Refusal(
                () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = members }),
                result => $"the transaction was expected to be cancelled but returned {result}");
            var (code, message) = error.CodeAndMessage();
            var reasons = error.BotoReasons();
            const string expectedMsg =
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[None, ValidationError]";
            Ensure(
                (code, message) == ("TransactionCanceledException", expectedMsg),
                $"a transaction with {Py.Repr(expression)} answered {Py.Repr((code, message))}, expected " +
                $"('TransactionCanceledException', {Py.Repr(expectedMsg)})");
            Ensure(
                reasons is { Count: 2 },
                $"{Py.Repr(expression)}: CancellationReasons is {Py.Repr(reasons)}, expected one per member (2)");
            Ensure(
                Py.Equal(reasons[0], Reason("None")),
                $"{Py.Repr(expression)}: the Put member's reason is {Py.Repr(reasons[0])}, expected Code None");
            Ensure(
                Py.Equal(reasons[1], Reason("ValidationError", IncorrectOperandType)),
                $"{Py.Repr(expression)}: the Update member's reason is {Py.Repr(reasons[1])}, expected " +
                $"ValidationError with {Py.Repr(IncorrectOperandType)}");

            var absent = await ddb.ConsistentItem(table, sibling);
            Ensure(absent is null, $"{Py.Repr(expression)}: the Put of the cancelled transaction was applied: {Py.Repr(absent)}");
            var kept = (await ddb.ConsistentItem(table, target))!;
            Ensure(
                Py.Equal(kept["dial"], Null()) && Py.Equal(kept["count"], N("4")) && kept["marks"].NS.ToHashSet().SetEquals(["1", "2"]),
                $"{Py.Repr(expression)}: the cancelled transaction changed the target item to {Py.Repr(kept)}");
        }

        // The legal neighbours in one transaction: arithmetic on the Number and DELETE on the set.
        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
        {
            TransactItems = Members("SET #c = #c + :one DELETE marks :gone", Item((":one", N("1")), (":gone", NS("1"))), Names(("#c", "count"))),
        });
        var written = await ddb.ConsistentItem(table, sibling);
        Ensure(
            Py.Equal(written, Item(("id", S("sibling")), ("note", S("written")))),
            $"the committed transaction's Put left {Py.Repr(written)}, expected the sibling item with note");
        var final = await ddb.ConsistentItem(table, target);
        Ensure(
            Py.Equal(final, Item(("id", S("typed")), ("dial", Null()), ("count", N("5")), ("marks", NS("2")))),
            $"the committed transaction left the target item as {Py.Repr(final)}, expected count 5, marks [2]");
    }
}
