// Translated from behavioral/dynamodb/check_transact_write_condition_check_unknown_return_values_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-condition-check-unknown-return-values-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteConditionCheckUnknownReturnValuesRejected
{
    private const string Check = "transact-write-condition-check-unknown-return-values-rejected";

    /// <summary>
    /// TransactWriteItems refuses a ConditionCheck ReturnValuesOnConditionCheckFailure outside
    /// ALL_OLD and NONE before any write; ALL_OLD returns the guard row when the condition fails.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-condition-check-unknown-return-values-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-twcc-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);
        var guard = Item(("acct", S("guard")), ("tier", S("gold")));
        await ddb.PutItemAsync(table, guard);
        static string Failed(string reply) => $"the request was expected to fail but returned {reply}";

        // ALL_NEW is a legal ReturnValues for UpdateItem, but not for a ConditionCheck.
        var exc = await Refusal(() => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Items(table, "ALL_NEW", "gold") }), Failed);
        var got = exc.CodeAndMessage();
        var want = (
            "ValidationException",
            "1 validation error detected: Value 'ALL_NEW' at " +
            "'transactItems.2.member.conditionCheck.returnValuesOnConditionCheckFailure' failed to " +
            "satisfy constraint: Member must satisfy enum value set: [ALL_OLD, NONE]");
        Ensure(got == want, $"ReturnValuesOnConditionCheckFailure=ALL_NEW answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        Ensure(await Read(ddb, table, "child") is null, "the refused transaction still wrote the Put row");

        exc = await Refusal(() => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Items(table, "ALL_OLD", "bronze") }), Failed);
        got = exc.CodeAndMessage();
        want = (
            "TransactionCanceledException",
            "Transaction cancelled, please refer cancellation reasons for specific reasons " +
            "[None, ConditionalCheckFailed]");
        Ensure(got == want, $"a failing ALL_OLD condition answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var reasons = exc.BotoReasons() ?? [];
        Ensure(
            Py.Equal(reasons.Select(r => r.GetValueOrDefault("Code")).ToList(), new[] { "None", "ConditionalCheckFailed" }),
            $"cancellation reasons were {Py.Repr(reasons)}");
        Ensure(
            Py.Equal(reasons[1].GetValueOrDefault("Item"), guard),
            $"ALL_OLD returned {Py.Repr(reasons[1].GetValueOrDefault("Item"))} for the failed check, expected the guard row");
        Ensure(!reasons[0].ContainsKey("Item"), $"the Put's reason carried an item: {Py.Repr(reasons[0])}");
        Ensure(await Read(ddb, table, "child") is null, "the cancelled transaction still wrote the Put row");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Items(table, "NONE", "gold") });
        var child = await Read(ddb, table, "child");
        Ensure(Py.Equal(child, Item(("acct", S("child")), ("tier", S("silver")))), $"the passing transaction stored {Py.Repr(child)}");
        Ensure(Py.Equal(await Read(ddb, table, "guard"), guard), "the ConditionCheck modified the guard row");
    }

    /// <summary>The check's <c>_items</c>: a Put of a new row guarded by a ConditionCheck on the existing guard row.</summary>
    private static List<TransactWriteItem> Items(string table, string mode, string requiredTier) =>
    [
        new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("acct", S("child")), ("tier", S("silver"))) } },
        new TransactWriteItem
        {
            ConditionCheck = new ConditionCheck
            {
                TableName = table,
                Key = Item(("acct", S("guard"))),
                ConditionExpression = "tier = :t",
                ExpressionAttributeValues = Item((":t", S(requiredTier))),
                ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure(mode),
            },
        },
    ];

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string acct) =>
        ddb.ConsistentItem(table, Item(("acct", S(acct))));
}
