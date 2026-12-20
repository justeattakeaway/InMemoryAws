// Translated from behavioral/dynamodb/check_delete_item_condition_in_with_101_operands_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-condition-in-with-101-operands-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemConditionInWith101OperandsRejected
{
    private const string Check = "delete-item-condition-in-with-101-operands-rejected";

    private static readonly (string?, string?) TooMany = (
        "ValidationException",
        "1 validation error detected: Invalid ConditionExpression: " +
        "The IN operator is provided with too many operands; number of operands: 101");

    private static readonly (string?, string?) NotMet = ("ConditionalCheckFailedException", "The conditional request failed");

    /// <summary>
    /// A DeleteItem condition whose IN lists 101 operands is refused and the item survives,
    /// while 100 operands are evaluated: no match keeps the item, a match on the 100th deletes it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-condition-in-with-101-operands-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-incap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120, _ => "the table did not become ACTIVE within 120 s");

        var key = Item(("pk", S("order-7")));
        var item = Item(("pk", S("order-7")), ("status", S("packed")));
        await ddb.PutItemAsync(table, item);
        var names = Names(("#st", "status"));

        var (expr, values) = Membership(101, "packed");
        var got = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table, Key = key, ConditionExpression = expr,
                ExpressionAttributeNames = names, ExpressionAttributeValues = values,
            }),
            answer => $"the request was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        Ensure(got == TooMany, $"a 101-operand IN answered {Py.Repr(got)}, expected {Py.Repr(TooMany)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, item), $"after the refused delete the item read back as {Py.Repr(kept)}");

        (expr, values) = Membership(100, "shipped");
        got = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest
            {
                TableName = table, Key = key, ConditionExpression = expr,
                ExpressionAttributeNames = names, ExpressionAttributeValues = values,
            }),
            answer => $"the request was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        Ensure(got == NotMet, $"a 100-operand IN with no match answered {Py.Repr(got)}, expected {Py.Repr(NotMet)}");
        kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, item), $"after the failed condition the item read back as {Py.Repr(kept)}");

        (expr, values) = Membership(100, "packed");
        var gone = await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = table, Key = key, ConditionExpression = expr,
            ExpressionAttributeNames = names, ExpressionAttributeValues = values, ReturnValues = ReturnValue.ALL_OLD,
        });
        Ensure(Py.Equal(gone.Attributes, item), $"the delete returned {Py.Repr(gone.Attributes)}");
        var after = await ddb.ConsistentItem(table, key);
        Ensure(after is null, $"the deleted item still reads back as {Py.Repr(after)}");
    }

    /// <summary><c>#st IN (...)</c> over <paramref name="count"/> placeholders; only the final one holds <paramref name="last"/>.</summary>
    private static (string Expression, Dictionary<string, AttributeValue> Values) Membership(int count, string last)
    {
        var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        for (var i = 0; i < count - 1; i++)
        {
            values[":c" + i.ToString(CultureInfo.InvariantCulture)] = S("stage-" + i.ToString(CultureInfo.InvariantCulture));
        }

        values[":c" + (count - 1).ToString(CultureInfo.InvariantCulture)] = S(last);
        return ("#st IN (" + string.Join(", ", values.Keys) + ")", values);
    }
}
