// Translated from behavioral/dynamodb/check_update_item_add_onto_stored_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-onto-stored-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddOntoStoredNullAttributeRejected
{
    private const string Check = "update-item-add-onto-stored-null-attribute-rejected";

    /// <summary>
    /// ADD onto an attribute stored as NULL is refused for a Number and a String Set operand and
    /// changes nothing; the same ADD applies once that attribute holds a Number, and onto an absent one.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-onto-stored-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-addnull-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, Math.Max(30.0, Math.Min(180.0, ctx.TimeLeftSeconds - 5.0))));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            status => $"table {Py.Repr(table)} stayed {Py.Repr(status)} past the wait");

        var key = Item(("acct", S("ledger-1")));
        var written = Item(("acct", S("ledger-1")), ("balance", Null()), ("labels", Null()), ("tally", N("5")));
        await ddb.PutItemAsync(table, written);

        Task<Dictionary<string, AttributeValue>?> Read() => ddb.ConsistentItem(table, key);

        var attempts = new[]
        {
            ("ADD balance :n", Item((":n", N("3")))),
            ("ADD labels :s", Item((":s", SS("urgent")))),
            ("ADD tally :n, balance :n", Item((":n", N("3")))),
        };
        foreach (var (expression, values) in attempts)
        {
            var got = await RefusedWith(
                () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = expression, ExpressionAttributeValues = values }),
                answer => $"the update was expected to be refused but returned {answer}");
            Ensure(
                Py.Equal(got, ("ValidationException", IncorrectOperandType)),
                $"{Py.Repr(expression)} onto a NULL attribute answered {Py.Repr(got)}, " +
                $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");
        }

        var after = await Read();
        Ensure(Py.Equal(after, written), $"refused ADDs changed the item to {Py.Repr(after)}, expected {Py.Repr(written)}");

        // Legal neighbours: ADD onto a stored Number, and onto an attribute the item lacks.
        var reply = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD tally :n, opened :n",
            ExpressionAttributeValues = Item((":n", N("3"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(
            Py.Equal(reply.Attributes, Item(("tally", N("8")), ("opened", N("3")))),
            $"ADD onto a Number and an absent attribute returned {Py.Repr(reply.Attributes)}");

        // Replace the NULL with a Number: the identical ADD that was refused now applies.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET balance = :zero",
            ExpressionAttributeValues = Item((":zero", N("0"))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD balance :n",
            ExpressionAttributeValues = Item((":n", N("3"))),
        });
        var final = await Read();
        var want = Item(("acct", S("ledger-1")), ("balance", N("3")), ("labels", Null()), ("tally", N("8")), ("opened", N("3")));
        Ensure(Py.Equal(final, want), $"after the accepted ADDs the item reads {Py.Repr(final)}, expected {Py.Repr(want)}");
    }
}
