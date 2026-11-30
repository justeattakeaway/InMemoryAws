// Translated from behavioral/dynamodb/check_execute_transaction_return_values_on_condition_failure_all_new_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-return-values-on-condition-failure-all-new-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionReturnValuesOnConditionFailureAllNewRejected
{
    private const string Check = "execute-transaction-return-values-on-condition-failure-all-new-rejected";

    /// <summary>
    /// A PartiQL transaction statement accepts only ALL_OLD or NONE as its condition-failure return:
    /// ALL_NEW refuses the whole transaction unapplied, while ALL_OLD hands back the stored item.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-return-values-on-condition-failure-all-new-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ptx-rv-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var original = Item(("sku", S("widget")), ("stock", N("4")));
        await ddb.PutItemAsync(table, original);

        var insert = $"INSERT INTO \"{table}\" VALUE {{'sku': 'gadget', 'stock': 1}}";
        var guarded = $"UPDATE \"{table}\" SET stock = 0 WHERE sku = 'widget' AND stock = 99";
        ExecuteTransactionRequest Request(string returns) => new()
        {
            TransactStatements =
            [
                new ParameterizedStatement { Statement = insert },
                new ParameterizedStatement { Statement = guarded, ReturnValuesOnConditionCheckFailure = new ReturnValuesOnConditionCheckFailure(returns) },
            ],
        };

        var bad = await Refusal(() => ddb.ExecuteTransactionAsync(Request("ALL_NEW")), result => $"the call was expected to be refused but returned {result}");
        var got = bad.CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "1 validation error detected: Value 'ALL_NEW' at " +
                "'transactStatements.2.member.returnValuesOnConditionCheckFailure' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [ALL_OLD, NONE]"),
            $"ALL_NEW on a transaction statement answered {Py.Repr(got)}");
        var leaked = await Stored(ddb, table, "gadget");
        Ensure(leaked is null, $"the refused transaction still inserted {Py.Repr(leaked)}");

        var cancelled = await Refusal(() => ddb.ExecuteTransactionAsync(Request("ALL_OLD")), result => $"the call was expected to be refused but returned {result}");
        got = cancelled.CodeAndMessage();
        Ensure(
            got == (
                "TransactionCanceledException",
                "Transaction cancelled, please refer cancellation reasons for specific reasons " +
                "[None, ConditionalCheckFailed]"),
            $"the guarded transaction answered {Py.Repr(got)}");
        var reasons = cancelled.CancellationReasons() ?? [];
        var codes = reasons.Select(r => r.Code).ToList();
        Ensure(Py.Equal(codes, new[] { "None", "ConditionalCheckFailed" }), $"cancellation reason codes were {Py.Repr(codes)}");
        Ensure(
            Py.Equal(reasons[1].Item, original),
            $"ALL_OLD returned {Py.Repr(reasons[1].Item)}, expected the stored item {Py.Repr(original)}");
        Ensure(reasons[0].Item is null, $"the statement that did not fail carried {Py.Repr(DynamoDbTransactChecks.BotoReason(reasons[0]))}");

        var after = (await Stored(ddb, table, "gadget"), await Stored(ddb, table, "widget"));
        Ensure(
            after.Item1 is null && Py.Equal(after.Item2, original),
            $"after the cancelled transaction the items read {Py.Repr(new object?[] { after.Item1, after.Item2 })}");
    }

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string sku) =>
        ddb.ConsistentItem(table, Item(("sku", S(sku))));
}
