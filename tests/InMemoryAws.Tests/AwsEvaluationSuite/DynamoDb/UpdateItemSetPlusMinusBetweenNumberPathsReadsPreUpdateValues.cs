// Translated from behavioral/dynamodb/check_update_item_set_plus_minus_between_number_paths_reads_pre_update_values.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-plus-minus-between-number-paths-reads-pre-update-values</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetPlusMinusBetweenNumberPathsReadsPreUpdateValues
{
    private const string Check = "update-item-set-plus-minus-between-number-paths-reads-pre-update-values";

    /// <summary>
    /// SET with + and - between two stored Number paths computes exact decimals from the values
    /// as they were before the update, for every action at once; the same + over a stored String
    /// is refused and leaves the item as it was.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-plus-minus-between-number-paths-reads-pre-update-values")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-arith-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("ledger")));
        await ddb.PutItemAsync(table, Item(
            ("id", S("ledger")),
            ("left", N("10.25")),
            ("right", N("3.5")),
            ("label", S("ten"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => await ddb.ConsistentItem(table, key) ?? [];

        // Both actions read the pre-update values: left - right and left + right, not a running total.
        var output = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #l = #l - #r, #r = #l + #r",
            ExpressionAttributeNames = Names(("#l", "left"), ("#r", "right")),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(output, Item(("left", N("6.75")), ("right", N("13.75")))),
            $"UPDATED_NEW after SET left = left - right, right = left + right was {Py.Repr(output)}, " +
            "expected left 6.75 and right 13.75");

        var after = await Stored();
        Ensure(
            Py.Equal(after.GetValueOrDefault("left"), N("6.75")) && Py.Equal(after.GetValueOrDefault("right"), N("13.75")),
            $"a consistent read after the arithmetic holds left={Py.Repr(after.GetValueOrDefault("left"))} " +
            $"right={Py.Repr(after.GetValueOrDefault("right"))}, expected 6.75 and 13.75");

        // Subtraction below zero stays exact and signed.
        output = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #d = #l - #r",
            ExpressionAttributeNames = Names(("#d", "delta"), ("#l", "left"), ("#r", "right")),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(output, Item(("delta", N("-7")))),
            $"SET delta = left - right (6.75 - 13.75) returned {Py.Repr(output)}, expected delta -7");

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET #l = #l + #s",
                ExpressionAttributeNames = Names(("#l", "left"), ("#s", "label")),
            }),
            answer => $"the update was expected to be refused but it applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ValidationException", IncorrectOperandType)),
            $"SET left = left + label, label a String, gave {Py.Repr(got)}, " +
            $"expected {Py.Repr(("ValidationException", IncorrectOperandType))}");

        var final = await Stored();
        var expected = Item(
            ("id", S("ledger")),
            ("left", N("6.75")),
            ("right", N("13.75")),
            ("delta", N("-7")),
            ("label", S("ten")));
        Ensure(
            Py.Equal(final, expected),
            $"after the refused String arithmetic the item is {Py.Repr(final)}, expected {Py.Repr(expected)}");
    }
}
