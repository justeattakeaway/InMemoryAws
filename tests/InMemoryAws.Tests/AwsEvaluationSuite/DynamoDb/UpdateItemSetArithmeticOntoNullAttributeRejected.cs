// Translated from behavioral/dynamodb/check_update_item_set_arithmetic_onto_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-arithmetic-onto-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetArithmeticOntoNullAttributeRejected
{
    private const string Check = "update-item-set-arithmetic-onto-null-attribute-rejected";

    /// <summary>
    /// SET arithmetic reading an attribute stored as NULL is refused for + and - alike and leaves
    /// the item unchanged; once that attribute holds a Number, both refused forms apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-arithmetic-onto-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nullmath-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(ctx.TimeLeftSeconds / 4)));

        var key = Item(("id", S("gauge-row")));
        await ddb.PutItemAsync(table, Item(("id", S("gauge-row")), ("needle", Null()), ("tally", N("10"))));
        var step = Item((":step", N("3")));

        foreach (var expression in new[] { "SET needle = needle + :step", "SET #n = :step - #n" })
        {
            var names = expression.Contains("#n", StringComparison.Ordinal) ? Names(("#n", "needle")) : null;
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = step,
                    ExpressionAttributeNames = names,
                }),
                answer => $"the arithmetic was expected to be refused but it returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
                $"{Py.Repr(expression)} with needle stored as NULL answered {Py.Repr((code, message))}, expected " +
                $"('ValidationException', {Py.Repr(IncorrectOperandType)})");
        }

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(untouched, Item(("id", S("gauge-row")), ("needle", Null()), ("tally", N("10")))),
            $"the refused arithmetic changed the item to {Py.Repr(untouched)}");

        // The legal neighbour: the identical arithmetic on a Number attribute of the same item.
        var bumped = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET tally = tally + :step",
            ExpressionAttributeValues = step,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(bumped, Item(("tally", N("13")))),
            $"SET tally = tally + :step on N 10 returned {Py.Repr(bumped)}, expected tally N 13");

        // Replacing the NULL with a Number makes the refused increment legal.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET needle = :step",
            ExpressionAttributeValues = step,
        });
        var raised = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET needle = needle + :step",
            ExpressionAttributeValues = step,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(raised, Item(("needle", N("6")))),
            $"SET needle = needle + :step after needle became N 3 returned {Py.Repr(raised)}, expected N 6");

        // The refused subtraction through a name placeholder now applies too: 3 - 6.
        var lowered = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #n = :step - #n",
            ExpressionAttributeNames = Names(("#n", "needle")),
            ExpressionAttributeValues = step,
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(lowered, Item(("needle", N("-3")))),
            $"SET #n = :step - #n with #n naming needle N 6 returned {Py.Repr(lowered)}, expected N -3");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final, Item(("id", S("gauge-row")), ("needle", N("-3")), ("tally", N("13")))),
            $"the item after the accepted updates is {Py.Repr(final)}, expected needle -3 and tally 13");
    }
}
