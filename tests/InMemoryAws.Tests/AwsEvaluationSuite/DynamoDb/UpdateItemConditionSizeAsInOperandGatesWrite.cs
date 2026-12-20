// Translated from behavioral/dynamodb/check_update_item_condition_size_as_in_operand_gates_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-size-as-in-operand-gates-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionSizeAsInOperandGatesWrite
{
    private const string Check = "update-item-condition-size-as-in-operand-gates-write";

    /// <summary>
    /// size() of a String Set is a valid left operand of IN in an UpdateItem condition: the write
    /// lands while the member count is in the list and is refused once a new member moves it out.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-size-as-in-operand-gates-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-szin-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, 120.0, status => $"table {table} still {Py.Repr(status)} after 120.0s");

        var key = Item(("pk", S("basket")));
        await ddb.PutItemAsync(table, Item(("pk", S("basket")), ("labels", SS("amber", "slate")), ("writes", N("0"))));

        Task<UpdateItemResponse> GatedBump(params int[] allowed)
        {
            var placeholders = string.Join(", ", allowed.Select((_, i) => $":c{i}"));
            var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
            for (var i = 0; i < allowed.Length; i++)
            {
                values[$":c{i}"] = N(allowed[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            values[":inc"] = N("1");
            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD writes :inc",
                ConditionExpression = $"size(labels) IN ({placeholders})",
                ExpressionAttributeValues = values,
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
        }

        var first = await GatedBump(1, 2);
        Ensure(
            Py.Equal(first.Attributes, Item(("writes", N("1")))),
            $"size(labels) IN (1, 2) with two members should apply the ADD; got {Py.Repr(first.Attributes)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD labels :more",
            ExpressionAttributeValues = Item((":more", SS("coral"))),
        });
        var got = await RefusedWith(() => GatedBump(1, 2), answer => $"the conditional update was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"size(labels) IN (1, 2) with three members answered {Py.Repr(got)}");
        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(held["writes"], N("1")), $"the refused conditional ADD still changed writes to {Py.Repr(held["writes"])}");

        // Legal neighbour: the same IN form whose list holds the new member count.
        var third = await GatedBump(2, 3);
        Ensure(
            Py.Equal(third.Attributes, Item(("writes", N("2")))),
            $"size(labels) IN (2, 3) with three members should apply the ADD; got {Py.Repr(third.Attributes)}");
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(final["writes"], N("2")) && Py.Equal(Sorted(final["labels"].SS), new[] { "amber", "coral", "slate" }),
            $"after two applied ADDs and one refusal the item reads {Py.Repr(final)}");
    }
}
