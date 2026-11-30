// Translated from behavioral/dynamodb/check_update_item_set_arithmetic_on_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-arithmetic-on-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetArithmeticOnStringSetRejected
{
    private const string Check = "update-item-set-arithmetic-on-string-set-rejected";

    /// <summary>
    /// `SET s = s + :n` and `SET s = s - :n` on a stored String Set are refused for the operand's data
    /// type and change nothing, while the same `+` on a Number and `ADD` on the set both apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-arithmetic-on-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-arith-ss-");
        await ddb.CreateKeyedTable(table, "h", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        var allowance = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        await ddb.UntilActive(table, allowance, _ => $"table was not ACTIVE within {allowance:F0}s");

        var key = Item(("h", S("card")));
        await ddb.PutItemAsync(table, Item(("h", S("card")), ("badges", SS("early", "helper")), ("visits", N("4"))));

        foreach (var op in new[] { "+", "-" })
        {
            var expression = $"SET badges = badges {op} :one";
            var (code, message) = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = expression,
                    ExpressionAttributeValues = Item((":one", N("1"))),
                }),
                answer => $"expected a refusal, the update succeeded with {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
                $"{Py.Repr(expression)} on a String Set answered {Py.Repr(code)} {Py.Repr(message)}, " +
                $"expected ValidationException {Py.Repr(IncorrectOperandType)}");
        }

        var afterRefusals = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(afterRefusals["badges"].SS), new List<string> { "early", "helper" })
                && Py.Equal(afterRefusals["visits"], N("4"))
                && Py.Equal(Sorted(afterRefusals.Keys), Sorted(["h", "badges", "visits"])),
            $"the refused arithmetic changed the item to {Py.Repr(afterRefusals)}");

        // Legal neighbours: the identical `+` on a Number attribute, and ADD of a set to the set.
        var counted = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET visits = visits + :one",
            ExpressionAttributeValues = Item((":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(counted, Item(("visits", N("5")))), $"SET visits = visits + :one returned {Py.Repr(counted)}");

        var grown = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD badges :more",
            ExpressionAttributeValues = Item((":more", SS("mentor"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(Sorted(grown?.GetValueOrDefault("badges")?.SS), new List<string> { "early", "helper", "mentor" }),
            $"ADD badges :more returned {Py.Repr(grown)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(final["badges"].SS), new List<string> { "early", "helper", "mentor" })
                && Py.Equal(final["visits"], N("5")),
            $"a consistent read after the legal updates returned {Py.Repr(final)}");
    }
}
