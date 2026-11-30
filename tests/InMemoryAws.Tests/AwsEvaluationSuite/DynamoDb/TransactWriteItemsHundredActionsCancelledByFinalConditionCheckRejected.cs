// Translated from behavioral/dynamodb/check_transact_write_items_hundred_actions_cancelled_by_final_condition_check_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbTransactChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-write-items-hundred-actions-cancelled-by-final-condition-check-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactWriteItemsHundredActionsCancelledByFinalConditionCheckRejected
{
    private const string Check = "transact-write-items-hundred-actions-cancelled-by-final-condition-check-rejected";
    private const int PutCount = 99;
    private const string GuardKey = "gate-record";

    /// <summary>
    /// A 100-action transaction whose last ConditionCheck fails is cancelled whole, with 100 reasons in
    /// request order (99 None, then ConditionalCheckFailed); once the guard holds, the same 100 commit.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_TransactWriteItems.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-write-items-hundred-actions-cancelled-by-final-condition-check-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-txcap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        await ddb.PutItemAsync(table, Item(("pk", S(GuardKey)), ("rev", N("1"))));

        var err = await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Actions(table, "2") }),
            result => $"the 100-action transaction was expected to be cancelled but committed: {result}");
        var expectedCodes = Enumerable.Repeat("None", PutCount).Append("ConditionalCheckFailed").ToList();
        var got = err.CodeAndMessage();
        var want = (
            "TransactionCanceledException",
            "Transaction cancelled, please refer cancellation reasons for specific reasons " +
            $"[{string.Join(", ", expectedCodes)}]");
        Ensure(got == want, $"expected {Py.Repr(want)}, got {Py.Repr(got)}");

        var reasons = err.BotoReasons();
        Ensure(reasons is not null, $"the cancellation carried no CancellationReasons list: {Py.Repr(reasons)}");
        var codes = reasons.Select(r => r.GetValueOrDefault("Code")).ToList();
        Ensure(
            Py.Equal(codes, expectedCodes),
            $"expected 100 reasons in request order, 99 'None' then 'ConditionalCheckFailed'; got {codes.Count} reasons: {Py.Repr(codes)}");
        var withMessage = reasons.Take(PutCount).Select((r, i) => (r, i)).Where(t => t.r.ContainsKey("Message")).Select(t => t.i).ToList();
        Ensure(withMessage.Count == 0, $"reasons for actions that had no error carried a Message at {Py.Repr(withMessage)}");
        Ensure(
            Equals(reasons[^1].GetValueOrDefault("Message"), "The conditional request failed"),
            $"the failed ConditionCheck's reason message was {Py.Repr(reasons[^1].GetValueOrDefault("Message"))}");

        var afterRefusal = await StoredByKey(ddb, table);
        Ensure(
            afterRefusal.Keys.SequenceEqual([GuardKey]),
            $"a cancelled transaction must write none of its 99 Puts; table holds {afterRefusal.Count} items: {Py.Repr(Sorted(afterRefusal.Keys).Take(5).ToList())}");
        Ensure(
            Py.Equal(afterRefusal[GuardKey].GetValueOrDefault("rev"), N("1")),
            $"the guard item changed: {Py.Repr(afterRefusal[GuardKey])}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = Actions(table, "1") });

        var afterCommit = await StoredByKey(ddb, table);
        var expectedKeys = Sorted(Enumerable.Range(0, PutCount).Select(n => $"slot-{n:000}").Append(GuardKey));
        Ensure(
            Sorted(afterCommit.Keys).SequenceEqual(expectedKeys),
            $"the satisfied 100-action transaction must write all 99 Puts; table holds {afterCommit.Count} items");
        var wrong = expectedKeys
            .Where(k => k != GuardKey && !Py.Equal(afterCommit[k]["ordinal"], N($"{int.Parse(k[5..], CultureInfo.InvariantCulture)}")))
            .ToList();
        Ensure(wrong.Count == 0, $"rows stored the wrong ordinal: {Py.Repr(wrong.Take(5).ToList())}");
        Ensure(
            Py.Equal(afterCommit[GuardKey], Item(("pk", S(GuardKey)), ("rev", N("1")))),
            $"a ConditionCheck must leave its item untouched, got {Py.Repr(afterCommit[GuardKey])}");
    }

    /// <summary>The check's <c>_actions</c>: 99 Puts of distinct rows, then one ConditionCheck on the guard item as the 100th action.</summary>
    private static List<TransactWriteItem> Actions(string table, string wantedRev) =>
    [
        .. Enumerable.Range(0, PutCount).Select(n => new TransactWriteItem
        {
            Put = new Put { TableName = table, Item = Item(("pk", S($"slot-{n:000}")), ("ordinal", N($"{n}"))) },
        }),
        new TransactWriteItem
        {
            ConditionCheck = new ConditionCheck
            {
                TableName = table,
                Key = Item(("pk", S(GuardKey))),
                ConditionExpression = "rev = :wanted",
                ExpressionAttributeValues = Item((":wanted", N(wantedRev))),
            },
        },
    ];
}
