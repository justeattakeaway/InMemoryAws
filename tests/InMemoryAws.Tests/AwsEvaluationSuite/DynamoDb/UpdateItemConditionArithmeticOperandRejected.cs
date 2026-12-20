// Translated from behavioral/dynamodb/check_update_item_condition_arithmetic_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-arithmetic-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionArithmeticOperandRejected
{
    private const string Check = "update-item-condition-arithmetic-operand-rejected";

    /// <summary>
    /// A condition expression has no arithmetic: '+' or '-' beside size() or a path is a syntax
    /// error naming the token, the item stays unchanged, and the bare comparison is accepted.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-arithmetic-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-condarith-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120.0, status => $"table {table} still {Py.Repr(status)} after 120.0s");

        var key = Item(("pk", S("ledger")));
        var stored = Item(("pk", S("ledger")), ("line_items", L(S("fee"), S("tax"))), ("amount_n", N("5")));
        await ddb.PutItemAsync(table, stored);

        Task<UpdateItemResponse> Bump(string condition) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1")), (":two", N("2"))),
        });

        var cases = new[]
        {
            ("size(line_items) + :one > :two", "+", ") + :one"),
            ("amount_n - :one > :two", "-", "amount_n - :one"),
        };
        foreach (var (condition, token, near) in cases)
        {
            var got = await RefusedWith(() => Bump(condition), answer => $"the update was expected to be refused but returned {answer}");
            var expected =
                "1 validation error detected: Invalid ConditionExpression: Syntax error; " +
                $"token: \"{token}\", near: \"{near}\"";
            Ensure(Py.Equal(got, ("ValidationException", expected)), $"condition {Py.Repr(condition)} answered {Py.Repr(got)}");
        }

        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, stored), $"a refused arithmetic condition still changed the item to {Py.Repr(held)}");

        // Legal neighbour: the same comparisons without the arithmetic term.
        foreach (var condition in new[] { "size(line_items) >= :two", "amount_n > :two" })
        {
            await Bump(condition);
        }

        var final = await ddb.ConsistentItem(table, key);
        var want = new Dictionary<string, AttributeValue>(stored) { ["hits"] = N("2") };
        Ensure(Py.Equal(final, want), $"both comparisons without arithmetic should apply the ADD; the item reads {Py.Repr(final)}");
    }
}
