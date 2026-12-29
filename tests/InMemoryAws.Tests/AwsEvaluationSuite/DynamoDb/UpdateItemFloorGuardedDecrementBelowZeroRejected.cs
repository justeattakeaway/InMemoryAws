// Translated from behavioral/dynamodb/check_update_item_floor_guarded_decrement_below_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-floor-guarded-decrement-below-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemFloorGuardedDecrementBelowZeroRejected
{
    private const string Check = "update-item-floor-guarded-decrement-below-zero-rejected";

    /// <summary>
    /// A decrement guarded by `stock &gt;= :n` succeeds down to exactly zero and is refused below it
    /// with ConditionalCheckFailedException, leaving the counter as it was; ALL_OLD returns it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/WorkingWithItems.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-floor-guarded-decrement-below-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-floor-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("sku", S("widget")));
        await ddb.PutItemAsync(table, Spread(key, ("stock", N("5")), ("shelf", S("a1"))));

        // ADD with a negative operand, gated on the stock covering the amount taken.
        Task<UpdateItemResponse> TakeByAdd(int amount, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD stock :delta",
                ConditionExpression = "stock >= :need",
                ExpressionAttributeValues = Item((":delta", Number(-amount)), (":need", Number(amount))),
                ReturnValues = ReturnValue.UPDATED_NEW,
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        var first = await TakeByAdd(3);
        Ensure(
            Py.Equal(first.Attributes, Item(("stock", N("2")))),
            $"taking 3 of 5 should leave stock 2 in UPDATED_NEW, got {Py.Repr(first.Attributes)}");

        var over = await Refusal(
            () => TakeByAdd(3, ReturnValuesOnConditionCheckFailure.ALL_OLD),
            answer => $"expected a refused write, but the call succeeded: {answer}");
        var got = over.CodeAndMessage();
        Ensure(got == ConditionFailed, $"taking 3 of 2 should fail its condition, got {Py.Repr(got)}");
        var expectedOld = Spread(key, ("stock", N("2")), ("shelf", S("a1")));
        Ensure(
            Py.Equal(over.OldItem(), expectedOld),
            $"ALL_OLD should return the unchanged item {Py.Repr(expectedOld)}, got {Py.Repr(over.OldItem())}");
        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusal, expectedOld),
            $"a refused decrement must leave the item as {Py.Repr(expectedOld)}, read {Py.Repr(afterRefusal)}");

        // SET arithmetic form: taking exactly what is left meets the inclusive floor.
        Task<UpdateItemResponse> TakeBySet(int amount) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET stock = stock - :n",
            ConditionExpression = "stock >= :n",
            ExpressionAttributeValues = Item((":n", Number(amount))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        var drained = await TakeBySet(2);
        Ensure(
            Py.Equal(drained.Attributes, Item(("stock", N("0")))),
            $"taking the last 2 should leave stock 0 in UPDATED_NEW, got {Py.Repr(drained.Attributes)}");

        var empty = await Refusal(
            () => TakeBySet(1),
            answer => $"expected a refused write, but the call succeeded: {answer}");
        got = empty.CodeAndMessage();
        Ensure(got == ConditionFailed, $"taking 1 of 0 should fail its condition, got {Py.Repr(got)}");
        Ensure(
            empty.OldItem() is null,
            "without ReturnValuesOnConditionCheckFailure the refusal carries no item, " +
            $"got {Py.Repr(empty.OldItem())}");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, Spread(key, ("stock", N("0")), ("shelf", S("a1")))),
            $"the counter should rest at 0 and never go negative, read {Py.Repr(final)}");
    }

    private static AttributeValue Number(int value) => N(value.ToString(CultureInfo.InvariantCulture));
}
