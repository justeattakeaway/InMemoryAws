// Translated from behavioral/dynamodb/check_transact_put_return_values_on_condition_failure_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-put-return-values-on-condition-failure-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactPutReturnValuesOnConditionFailureOutsideEnumRejected
{
    private const string Check = "transact-put-return-values-on-condition-failure-outside-enum-rejected";

    private static Dictionary<string, AttributeValue> Original() => Item(("pk", S("ledger-17")), ("state", S("pending")), ("units", N("4")));

    /// <summary>
    /// A transactional Put whose ReturnValuesOnConditionCheckFailure is outside {ALL_OLD, NONE} is
    /// refused with a validation error and writes nothing, while ALL_OLD returns the old item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-put-return-values-on-condition-failure-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-txrv-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTablePolling(ddb, table));
        await ddb.UntilActive(table, 180, _ => "table not ACTIVE after 180s");
        var original = Original();
        await ddb.PutItemAsync(table, original);

        var replacement = Item(("pk", S("ledger-17")), ("state", S("settled")), ("units", N("9")));
        TransactWriteItemsRequest Put(string condition, string rv) => new()
        {
            TransactItems =
            [
                new TransactWriteItem
                {
                    Put = new Put
                    {
                        TableName = table,
                        Item = replacement,
                        ConditionExpression = condition,
                        ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure(rv),
                    },
                },
            ],
        };
        static string Accepted(string outcome) => $"the request was accepted but should have been refused: {outcome}";

        // Control: ALL_OLD on a failing condition hands back the stored item in the cancellation reason.
        var resp = await Refusal(() => ddb.TransactWriteItemsAsync(Put("attribute_not_exists(pk)", "ALL_OLD")), Accepted);
        Ensure(resp.Code == "TransactionCanceledException", $"ALL_OLD control: expected a cancellation, got {Py.Repr(resp.Code)}");
        var reasons = resp.BotoReasons() ?? [];
        Ensure(reasons.Count == 1, $"expected one cancellation reason, got {Py.Repr(reasons)}");
        Ensure(Equals(reasons[0].GetValueOrDefault("Code"), "ConditionalCheckFailed"), $"reason was {Py.Repr(reasons[0])}");
        Ensure(
            Py.Equal(reasons[0].GetValueOrDefault("Item"), original),
            $"ALL_OLD returned {Py.Repr(reasons[0].GetValueOrDefault("Item"))}, expected the stored item {Py.Repr(original)}");

        // The refused value: ALL_NEW is a valid ReturnValues for writes, but not for this member.
        var got = (await Refusal(() => ddb.TransactWriteItemsAsync(Put("attribute_exists(pk)", "ALL_NEW")), Accepted)).CodeAndMessage();
        var expected = (
            "ValidationException",
            "1 validation error detected: Value 'ALL_NEW' at " +
            "'transactItems.1.member.put.returnValuesOnConditionCheckFailure' failed to satisfy " +
            "constraint: Member must satisfy enum value set: [ALL_OLD, NONE]");
        Ensure(got == expected, $"expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        var stored = await ddb.ConsistentItem(table, Item(("pk", original["pk"])));
        Ensure(Py.Equal(stored, original), $"a refused Put must leave the item untouched; it reads {Py.Repr(stored)}");

        // Legal neighbour: the same Put with NONE and a satisfied condition is applied.
        await ddb.TransactWriteItemsAsync(Put("attribute_exists(pk)", "NONE"));
        stored = await ddb.ConsistentItem(table, Item(("pk", original["pk"])));
        Ensure(Py.Equal(stored, replacement), $"the Put with NONE should have replaced the item; it reads {Py.Repr(stored)}");
    }
}
