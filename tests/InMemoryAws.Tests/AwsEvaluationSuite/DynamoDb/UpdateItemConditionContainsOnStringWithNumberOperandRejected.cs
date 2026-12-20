// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_string_with_number_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-string-with-number-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnStringWithNumberOperandRejected
{
    private const string Check = "update-item-condition-contains-on-string-with-number-operand-rejected";

    /// <summary>
    /// contains on a String attribute takes a String operand: digits sent as a Number never match
    /// the text that holds them, so the UpdateItem is refused, while the same digits as a String apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-string-with-number-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-csn-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("pk", S("order-1")));
        await ddb.PutItemAsync(table, Item(("pk", S("order-1")), ("ref", S("INV-2024-77")), ("state", S("open"))));

        Task<UpdateItemResponse> Close(AttributeValue needle) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #s = :closed",
            ConditionExpression = "contains(#r, :needle)",
            ExpressionAttributeNames = Names(("#s", "state"), ("#r", "ref")),
            ExpressionAttributeValues = Item((":closed", S("closed")), (":needle", needle)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var got = await RefusedWith(() => Close(N("2024")), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"contains on a String with a Number operand answered {Py.Repr(got)}");
        var unchanged = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(unchanged["state"], S("open")),
            $"state is {Py.Repr(unchanged["state"])} after the refused write; expected it still open");

        var applied = await Close(S("2024"));
        Ensure(
            Py.Equal(applied.Attributes, Item(("state", S("closed")))),
            $"contains with the String operand returned {Py.Repr(applied.Attributes)}");
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Item(("pk", S("order-1")), ("ref", S("INV-2024-77")), ("state", S("closed")))),
            $"the item read back as {Py.Repr(final)} after the String-operand write");
    }
}
