// Translated from behavioral/dynamodb/check_update_set_arithmetic_on_list_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-set-arithmetic-on-list-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateSetArithmeticOnListOperandRejected
{
    private const string Check = "update-set-arithmetic-on-list-operand-rejected";

    private const string WrongType = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// SET arithmetic refuses a List attribute on either side of + and -, leaving the item as it
    /// was, while the same expression over a Number attribute computes the new value.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-set-arithmetic-on-list-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-arith-list-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(() => DropTableUntilGone(ctx, ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        var key = Item(("id", S("counter-1")));
        var stored = Item(
            ("id", S("counter-1")),
            ("readings", L(N("4"), N("6"))),
            ("tally", N("40")));
        await ddb.PutItemAsync(table, stored);
        var step = Item((":step", N("3")));
        var expected = ("ValidationException", WrongType);

        (string Expression, string What)[] refused =
        [
            ("SET readings = readings + :step", "List as the left operand of +"),
            ("SET tally = :step + readings", "List as the right operand of +"),
            ("SET tally = :step - readings", "List as the right operand of -"),
            ("SET tally = readings - :step", "List as the left operand of -"),
        ];
        foreach (var (expression, what) in refused)
        {
            var got = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = step,
                }),
                answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, expected),
                $"{Py.Repr(expression)} ({what}) answered {Py.Repr(got)}, " +
                $"expected {Py.Repr(expected)}");
        }

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(unchanged, stored),
            $"refused arithmetic updates changed the item: {Py.Repr(unchanged)}, expected {Py.Repr(stored)}");

        // Legal neighbour: the same arithmetic over the Number attribute.
        var resp = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET tally = tally - :step",
            ExpressionAttributeValues = step,
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(resp.Attributes, Item(("tally", N("37")))),
            $"SET tally = tally - :step returned {Py.Repr(resp.Attributes)}, expected tally 37");

        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored, StringComparer.Ordinal) { ["tally"] = N("37") };
        Ensure(
            Py.Equal(final, want),
            $"after the accepted arithmetic the item reads {Py.Repr(final)}; readings must be untouched " +
            "and tally must be 37");
    }
}
