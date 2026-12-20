// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_literal_number_operand_fails_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-literal-number-operand-fails-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnLiteralNumberOperandFailsTheWrite
{
    private const string Check = "update-item-condition-contains-on-literal-number-operand-fails-the-write";

    /// <summary>
    /// contains() whose first operand is a Number value is false rather than refused: a digit run,
    /// the equal number and a digit string all fail the write; the same digits as a String hold.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-literal-number-operand-fails-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-litnum-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("acct", S("ledger-9")));
        await ddb.PutItemAsync(table, Item(("acct", S("ledger-9")), ("tally", N("0"))));

        Task<UpdateItemResponse> Tick(AttributeValue subject, AttributeValue needle) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD tally :one",
            ConditionExpression = "contains(:subject, :needle)",
            ExpressionAttributeValues = Item((":subject", subject), (":needle", needle), (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<AttributeValue> Tally() => (await ddb.ConsistentItem(table, key))!["tally"];

        foreach (var (label, needle) in new[] { ("a digit run", N("56")), ("the equal number", N("4567")), ("a digit string", S("56")) })
        {
            var got = await RefusedWith(() => Tick(N("4567"), needle), answer => $"the conditional update went through: {answer}");
            Ensure(Py.Equal(got, ConditionFailed), $"contains on the Number 4567 with {label} answered {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
            var seen = await Tally();
            Ensure(Py.Equal(seen, N("0")), $"after contains with {label} failed, tally read back as {Py.Repr(seen)}");
        }

        var applied = await Tick(S("4567"), S("56"));
        Ensure(
            Py.Equal(applied.Attributes, Item(("tally", N("1")))),
            $"contains on the String '4567' with '56' returned {Py.Repr(applied.Attributes)}, expected tally 1");
        var after = await Tally();
        Ensure(Py.Equal(after, N("1")), $"once the String form held, tally read back as {Py.Repr(after)}, expected 1");
    }
}
