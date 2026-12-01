// Translated from behavioral/dynamodb/check_update_item_add_onto_stored_string_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-add-onto-stored-string-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAddOntoStoredStringAttributeRejected
{
    private const string Check = "update-item-add-onto-stored-string-attribute-rejected";

    /// <summary>
    /// ADD whose target attribute is stored as a String is refused, with a Number or a String Set
    /// operand alike, and nothing in the item changes; ADD onto a stored Number still adds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-add-onto-stored-string-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-addstr-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("counter")));
        await ddb.PutItemAsync(table, Item(("id", S("counter")), ("tally", N("4")), ("code", S("12"))));

        // Positive control: the same ADD onto a stored Number applies.
        var output = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD tally :n",
            ExpressionAttributeValues = Item((":n", N("3"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(output, Item(("tally", N("7")))), $"ADD tally 3 onto 4 returned {Py.Repr(output)}, expected 7");

        foreach (var (label, operand) in new[] { ("a Number", N("3")), ("a String Set", SS("x")) })
        {
            var got = (await Refusal(
                () => ddb.UpdateItemAsync(new UpdateItemRequest
                {
                    TableName = table,
                    Key = key,
                    UpdateExpression = "ADD tally :one, code :v",
                    ExpressionAttributeValues = Item((":one", N("1")), (":v", operand)),
                }),
                answer => $"ADD onto a String was expected to be refused but applied: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ("ValidationException", IncorrectOperandType)),
                $"ADD onto the stored String 'code' with {label} operand gave {Py.Repr(got)}, " +
                $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");
            var item = await ddb.ConsistentItem(table, key) ?? [];
            var expected = Item(("id", S("counter")), ("tally", N("7")), ("code", S("12")));
            Ensure(
                Py.Equal(item, expected),
                $"after the refused ADD with {label} operand the item is {Py.Repr(item)}; the sibling " +
                $"ADD tally must not apply either, expected {Py.Repr(expected)}");
        }

        // The identical ADD applies once the attribute holds a Number.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET code = :num",
            ExpressionAttributeValues = Item((":num", N("12"))),
        });
        output = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD tally :one, code :v",
            ExpressionAttributeValues = Item((":one", N("1")), (":v", N("3"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(output, Item(("tally", N("8")), ("code", N("15")))),
            $"ADD onto code once it is the Number 12 returned {Py.Repr(output)}, expected tally 8 and code 15");
    }
}
