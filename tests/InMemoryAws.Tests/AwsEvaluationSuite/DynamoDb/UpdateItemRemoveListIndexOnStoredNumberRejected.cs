// Translated from behavioral/dynamodb/check_update_item_remove_list_index_on_stored_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-remove-list-index-on-stored-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemRemoveListIndexOnStoredNumberRejected
{
    private const string Check = "update-item-remove-list-index-on-stored-number-rejected";

    private const string PathRefused = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// REMOVE of an index path whose attribute holds a stored Number is refused, also alongside a
    /// legal REMOVE in the same expression, and the item is untouched; on a List it removes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-remove-list-index-on-stored-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-rmidx-num-");

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitSeconds(ctx, reserve: 5.0, floor: 10.0) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: Math.Max(5, (int)(WaitSeconds(ctx) / 2)));

        var key = Item(("pk", S("gauge")));
        var original = Item(
            ("pk", S("gauge")),
            ("reading", N("42")),
            ("history", L(N("40"), N("41"))));
        await ddb.PutItemAsync(table, original);

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE reading[0]" }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", PathRefused)),
            $"REMOVE reading[0] over a stored Number answered {Py.Repr(code)} {Py.Repr(message)}, expected " +
            $"ValidationException {Py.Repr(PathRefused)}");

        // The legal REMOVE beside it is not applied when one path is refused.
        (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest { TableName = table, Key = key, UpdateExpression = "REMOVE history[0], reading[0]" }),
            answer => $"the update was expected to be refused but succeeded: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ("ValidationException", PathRefused)),
            $"REMOVE history[0], reading[0] answered {Py.Repr(code)} {Py.Repr(message)}, expected " +
            $"ValidationException {Py.Repr(PathRefused)}");

        var unchanged = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(unchanged, original), $"after the refusals the item reads {Py.Repr(unchanged)}");

        // The legal neighbour: the same index removal on the stored List shifts its elements.
        var old = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE history[0]",
            ReturnValues = ReturnValue.UPDATED_OLD,
        })).Attributes;
        Ensure(
            Py.Equal(old, Item(("history", L(N("40"))))),
            $"UPDATED_OLD for REMOVE history[0] returned {Py.Repr(old)}");

        var final = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(original) { ["history"] = L(N("41")) };
        Ensure(Py.Equal(final, expected), $"after the legal REMOVE the item reads {Py.Repr(final)}");
    }
}
