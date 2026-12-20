// Translated from behavioral/dynamodb/check_update_item_set_operand_through_number_set_index_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-set-operand-through-number-set-index-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemSetOperandThroughNumberSetIndexRejected
{
    private const string Check = "update-item-set-operand-through-number-set-index-rejected";

    /// <summary>
    /// A SET operand that indexes into a number set, or dereferences a string, names no attribute:
    /// UpdateItem is refused and writes nothing, while the same copy out of a real list succeeds.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-set-operand-through-number-set-index-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-nsopnd-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        const string missingOperand = "The provided expression refers to an attribute that does not exist in the item";
        var key = Item(("id", S("gauge-7")));
        var stored = Item(
            ("id", S("gauge-7")),
            ("readings", NS("11", "23", "35")),
            ("label", S("north")),
            ("history", L(N("11"), S("calibrated"))));
        await ddb.PutItemAsync(table, stored);

        static string Accepted(string answer) => $"the update was expected to be refused but succeeded: {answer}";
        var got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "SET firstReading = readings[0]" }),
            Accepted);
        Ensure(Py.Equal(got, ("ValidationException", missingOperand)), $"copying readings[0] out of a number set answered {Py.Repr(got)}");

        got = await RefusedWith(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET firstReading = #lb.#part",
                ExpressionAttributeNames = Names(("#lb", "label"), ("#part", "prefix")),
            }),
            Accepted);
        Ensure(Py.Equal(got, ("ValidationException", missingOperand)), $"copying label.prefix out of a string answered {Py.Repr(got)}");

        var afterRefusals = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(WithSortedSets(afterRefusals), WithSortedSets(stored)),
            $"the refused updates changed the item; it now reads {Py.Repr(afterRefusals)}");

        var copied = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET firstReading = history[0]",
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(Py.Equal(copied, Item(("firstReading", N("11")))), $"copying history[0] out of a list returned {Py.Repr(copied)}");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(WithSortedSets(final), WithSortedSets(new Dictionary<string, AttributeValue>(stored) { ["firstReading"] = N("11") })),
            $"after the list copy the item reads {Py.Repr(final)}");
    }
}
