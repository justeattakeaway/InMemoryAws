// Translated from behavioral/dynamodb/check_update_item_delete_action_subtracts_members_from_binary_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-delete-action-subtracts-members-from-binary-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemDeleteActionSubtractsMembersFromBinarySet
{
    private const string Check = "update-item-delete-action-subtracts-members-from-binary-set";

    /// <summary>
    /// DELETE with a binary-set operand removes exactly the listed members (a non-member is ignored)
    /// and keeps the rest; the same action with a scalar binary operand is refused and changes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-delete-action-subtracts-members-from-binary-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bsdel-");
        await ddb.CreateKeyedTable(table, "k", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: WaitAttempts(ctx))());
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: WaitAttempts(ctx));

        var key = Item(("k", S("bin-set-row")));
        byte[] first = [0x00, 0x01], second = [0x7f], third = [0xc3, 0xa9, 0x00];
        byte[] absent = [0x55, 0x55];
        await ddb.PutItemAsync(table, Item(("k", S("bin-set-row")), ("payloads", BS(first, second, third))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "DELETE payloads :gone",
            ExpressionAttributeValues = Item((":gone", BS(second, absent))),
        });
        var after = Members((await ddb.ConsistentItem(table, key))!);
        var expected = SortedBytes(new[] { first, third });
        Ensure(
            Py.Equal(after, expected),
            $"DELETE of one member and one non-member left {Py.Repr(after)}, " +
            $"expected {Py.Repr(expected)}");

        var got = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "DELETE payloads :gone",
                ExpressionAttributeValues = Item((":gone", B(first))),
            }),
            accepted => $"DELETE with a scalar binary operand was accepted: {accepted}")).CodeAndMessage();
        (string, string) want = (
            "ValidationException",
            "1 validation error detected: Invalid UpdateExpression: Incorrect operand type for " +
            "operator or function; operator: DELETE, operand type: Binary, " +
            "typeSet: ALLOWED_FOR_DELETE_OPERAND");
        Ensure(Py.Equal(got, want), $"DELETE with a scalar binary operand answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var unchanged = Members((await ddb.ConsistentItem(table, key))!);
        Ensure(
            Py.Equal(unchanged, expected),
            $"a refused DELETE changed the binary set to {Py.Repr(unchanged)}");
    }

    /// <summary>The check's <c>_wait_cfg</c>: what the budget leaves, less a minute, in 2-second tries, at least five.</summary>
    private static int WaitAttempts(FidelityContext ctx) =>
        Math.Max(5, (int)(Math.Max(0.0, ctx.TimeLeftSeconds - 60.0) / 2));

    /// <summary>The check's <c>_members</c>, sorted: the binary set's members.</summary>
    private static List<byte[]> Members(Dictionary<string, AttributeValue> item) => SortedBytes(item["payloads"].BS);
}
