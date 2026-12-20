// Translated from behavioral/dynamodb/check_update_item_list_append_number_set_value_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-list-append-number-set-value-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemListAppendNumberSetValueOperandRejected
{
    private const string Check = "update-item-list-append-number-set-value-operand-rejected";

    /// <summary>
    /// list_append refuses a Number Set value in either operand position before reading the item,
    /// so neither a stored nor an absent item changes; the same append with a List value succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-list-append-number-set-value-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lans-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTableBackingOff(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var stored = Item(("id", S("readings")), ("samples", L(N("7"))));
        await ddb.PutItemAsync(table, stored);
        var key = Item(("id", stored["id"]));
        var operand = "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator or function: list_append, operand type: NS";

        var grown = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET samples = list_append(samples, :extra)",
            ExpressionAttributeValues = Item((":extra", L(N("8"), N("9")))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        var wantSamples = L(N("7"), N("8"), N("9"));
        Ensure(
            Py.Equal(grown.Attributes, Item(("samples", wantSamples))),
            $"appending a List value returned {Py.Repr(grown.Attributes)}, expected {Py.Repr(wantSamples)}");

        var numberSet = Item((":extra", NS("8", "9")));
        static string Accepted(string answer) => $"the update was expected to be refused but returned {answer}";
        foreach (var expression in new[] { "SET samples = list_append(samples, :extra)", "SET samples = list_append(:extra, samples)" })
        {
            var got = await RefusedWith(
                () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = expression, ExpressionAttributeValues = numberSet }),
                Accepted);
            Ensure(Py.Equal(got, ("ValidationException", operand)), $"{Py.Repr(expression)} with a Number Set value answered {Py.Repr(got)}");
        }

        var item = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(item, new Dictionary<string, AttributeValue>(stored) { ["samples"] = wantSamples }),
            $"a refused append changed the stored item: {Py.Repr(item)}");

        var ghost = Item(("id", S("never-written")));
        var ghostGot = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = ghost,
                UpdateExpression = "SET samples = list_append(:extra, :extra)",
                ExpressionAttributeValues = numberSet,
            }),
            Accepted);
        Ensure(Py.Equal(ghostGot, ("ValidationException", operand)), $"appending two Number Set values on an absent item answered {Py.Repr(ghostGot)}");
        var absent = await ddb.ConsistentItem(table, ghost);
        Ensure(absent is null || absent.Count == 0, $"a refused update created an item: {Py.Repr(absent)}");
    }
}
