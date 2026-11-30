// Translated from behavioral/dynamodb/check_update_item_delete_action_removes_number_set_members_by_numeric_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-action-removes-number-set-members-by-numeric-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteActionRemovesNumberSetMembersByNumericValue
{
    private const string Check = "update-item-delete-action-removes-number-set-members-by-numeric-value";

    /// <summary>
    /// DELETE with a number-set operand removes members equal by numeric value, whatever their
    /// spelling, and keeps the rest; a string-set operand against the number set is refused.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-action-removes-number-set-members-by-numeric-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-nsdel-");
        await ddb.CreateKeyedTable(table, "rid", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: BudgetedAttempts(ctx))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: BudgetedAttempts(ctx));

        var key = Item(("rid", S("scoreboard")));
        await ddb.PutItemAsync(table, Item(("rid", S("scoreboard")), ("scores", NS("3", "7.25", "-40", "1E2"))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE scores :drop",
            ExpressionAttributeValues = Item((":drop", NS("3.0", "7.250", "100", "8"))),
        });
        var left = Numbers((await ddb.ConsistentItem(table, key))!);
        Ensure(
            left.SequenceEqual(new[] { -40m }),
            $"DELETE of 3.0, 7.250, 100 and the non-member 8 left {Py.Repr(left)}, " +
            "expected only -40");

        var answer = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "DELETE scores :drop",
                ExpressionAttributeValues = Item((":drop", SS("-40"))),
            }),
            accepted => $"DELETE of a string set from a number set was accepted: {accepted}")).CodeAndMessage();
        (string, string) expected = ("ValidationException", IncorrectOperandType);
        Ensure(
            Py.Equal(answer, expected),
            $"DELETE of a string set from a number set answered {Py.Repr(answer)}, expected {Py.Repr(expected)}");

        var kept = Numbers((await ddb.ConsistentItem(table, key))!);
        Ensure(
            kept.SequenceEqual(new[] { -40m }),
            $"a refused DELETE changed the number set to {Py.Repr(kept)}");
    }

    /// <summary>The check's <c>_budgeted_wait</c>: what the budget leaves, less a minute, in 2-second tries, at least five.</summary>
    private static int BudgetedAttempts(FidelityContext ctx) =>
        Math.Max(5, (int)(Math.Max(0.0, ctx.TimeLeftSeconds - 60.0) / 2));

    /// <summary>The check's <c>_numbers</c>, sorted: the number set's distinct members by value.</summary>
    private static List<decimal> Numbers(Dictionary<string, AttributeValue> item) =>
        [.. item["scores"].NS.Select(v => decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture)).Distinct().Order()];
}
