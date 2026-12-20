// Translated from behavioral/dynamodb/check_update_item_list_append_binary_set_value_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-binary-set-value-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendBinarySetValueOperandRejected
{
    private const string Check = "update-item-list-append-binary-set-value-operand-rejected";

    /// <summary>
    /// A Binary Set value given to list_append refuses the whole update, so a REMOVE in the same
    /// request is not applied; the same request with a List of Binary values applies both clauses.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-binary-set-value-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-labs-");
        await ddb.CreateKeyedTable(table, "blob_id", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("blob_id", S("chunks")));
        var original = Item(("blob_id", S("chunks")), ("parts", L(B([0x00, 0x01]))), ("draft", Bool(true)));
        await ddb.PutItemAsync(table, original);
        var operand = "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: list_append, operand type: BS";

        const string expression = "SET parts = list_append(parts, :more) REMOVE draft";
        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = expression,
                ExpressionAttributeValues = Item((":more", BS([0x02], [0x03]))),
            }),
            reply => $"a refusal was expected, the update answered {reply}");
        Ensure(Py.Equal(got, ("ValidationException", operand)), $"{Py.Repr(expression)} with a Binary Set value answered {Py.Repr(got)}");
        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, original), $"the refused update changed the item: {Py.Repr(item)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expression,
            ExpressionAttributeValues = Item((":more", L(B([0x02]), B([0x03])))),
        });
        item = await ddb.ConsistentItem(table, key);
        var want = Item(("blob_id", S("chunks")), ("parts", L(B([0x00, 0x01]), B([0x02]), B([0x03]))));
        Ensure(Py.Equal(item, want), $"the List append with REMOVE should leave {Py.Repr(want)}, read {Py.Repr(item)}");
    }
}
