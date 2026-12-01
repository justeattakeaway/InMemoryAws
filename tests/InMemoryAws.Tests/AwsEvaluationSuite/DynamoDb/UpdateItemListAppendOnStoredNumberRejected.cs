// Translated from behavioral/dynamodb/check_update_item_list_append_on_stored_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-on-stored-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendOnStoredNumberRejected
{
    private const string Check = "update-item-list-append-on-stored-number-rejected";

    /// <summary>
    /// list_append whose path operand holds a stored Number is refused and nothing in the item
    /// changes, while the same append onto the item's stored List succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-on-stored-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lapp-num-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitSeconds(ctx, reserve: 5.0, floor: 10.0) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(WaitSeconds(ctx) / 2)));

        var key = Item(("pk", S("basket")));
        Dictionary<string, AttributeValue> Original() => Item(
            ("pk", S("basket")),
            ("count", N("7")),
            ("lines", L(S("apple"))));
        await ddb.PutItemAsync(table, Original());
        Dictionary<string, AttributeValue> Tail() => Item((":more", L(S("pear"))));

        // The expression is well formed; only the stored type of #c makes it illegal.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #c = list_append(#c, :more)",
                ExpressionAttributeNames = Names(("#c", "count")),
                ExpressionAttributeValues = Tail(),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"list_append over a stored Number answered {Py.Repr(code)} {Py.Repr(message)}, expected " +
            $"ValidationException {Py.Repr(IncorrectOperandType)}");

        // A refused action in a multi-action expression applies none of the others.
        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #l = list_append(#l, :more), #c = list_append(:more, #c)",
                ExpressionAttributeNames = Names(("#c", "count"), ("#l", "lines")),
                ExpressionAttributeValues = Tail(),
            }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", IncorrectOperandType)),
            $"a combined append with a stored Number second operand answered {Py.Repr(code)} {Py.Repr(message)}");

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(unchanged, Original()), $"after the refusals the item reads {Py.Repr(unchanged)}");

        // The legal neighbour: the same function over the stored List appends.
        var appended = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #l = list_append(#l, :more)",
            ExpressionAttributeNames = Names(("#l", "lines")),
            ExpressionAttributeValues = Tail(),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(appended, Item(("lines", L(S("apple"), S("pear"))))),
            $"list_append over the stored List returned {Py.Repr(appended)}");

        var final = await ddb.ConsistentItem(table, key);
        var expected = Original();
        expected["lines"] = L(S("apple"), S("pear"));
        Ensure(Py.Equal(final, expected), $"after the legal append the item reads {Py.Repr(final)}");
    }
}
