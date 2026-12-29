// Translated from behavioral/dynamodb/check_execute_transaction_attribute_type_mismatch_on_number_set_cancels_both_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-transaction-attribute-type-mismatch-on-number-set-cancels-both-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteTransactionAttributeTypeMismatchOnNumberSetCancelsBothRejected
{
    private const string Check = "execute-transaction-attribute-type-mismatch-on-number-set-cancels-both-rejected";

    /// <summary>
    /// In ExecuteTransaction, attribute_type(path, 'SS') is false on a Number Set, so that statement
    /// fails with ConditionalCheckFailed and cancels its true 'NS' sibling; with 'NS' on both, both apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.attribute_type.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.multiplestatements.transactions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-transaction-attribute-type-mismatch-on-number-set-cancels-both-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-etx-ns-");
        await ddb.CreateKeyedTable(table, "sensor", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, Cap(ctx, 180.0, 60.0, 10.0), state => $"table stayed {Py.Repr(state)} instead of becoming ACTIVE");

        var seeded = new Dictionary<string, Dictionary<string, AttributeValue>>(StringComparer.Ordinal)
        {
            ["north"] = Item(("sensor", S("north")), ("readings", NS("4", "-1.5"))),
            ["south"] = Item(("sensor", S("south")), ("readings", NS("9"))),
        };
        foreach (var item in seeded.Values)
        {
            await ddb.PutItemAsync(table, item);
        }

        var err = await Refusal(
            () => ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
            {
                TransactStatements = [Mark(table, "north", "NS"), Mark(table, "south", "SS")],
            }),
            result => $"the transaction was expected to be cancelled but committed: {result}");
        var expected = (
            "TransactionCanceledException",
            "Transaction cancelled, please refer cancellation reasons for specific reasons " +
            "[None, ConditionalCheckFailed]");
        var got = err.CodeAndMessage();
        Ensure(got == expected, $"the mixed transaction answered {Py.Repr(got)}, expected {Py.Repr(expected)}");
        var reasons = (err.CancellationReasons() ?? []).Select(r => ((string?)r.Code, (string?)r.Message)).ToList();
        Ensure(
            reasons.SequenceEqual([("None", null), ("ConditionalCheckFailed", "The conditional request failed")]),
            $"cancellation reasons were {Py.Repr(reasons)}");

        async Task<Dictionary<string, AttributeValue>> Read(string sensor) => await ddb.ConsistentItem(table, Item(("sensor", S(sensor)))) ?? [];

        foreach (var (sensor, item) in seeded)
        {
            var now = await Read(sensor);
            Ensure(
                !now.ContainsKey("checked"),
                $"the cancelled transaction still wrote 'checked' on {Py.Repr(sensor)}: {Py.Repr(now)}");
            Ensure(
                Numbers(now.GetValueOrDefault("readings")).SetEquals(Numbers(item["readings"])),
                $"{Py.Repr(sensor)} readings changed to {Py.Repr(now.GetValueOrDefault("readings"))}");
        }

        await ddb.ExecuteTransactionAsync(new ExecuteTransactionRequest
        {
            TransactStatements = [Mark(table, "north", "NS"), Mark(table, "south", "NS")],
        });
        foreach (var sensor in seeded.Keys)
        {
            var now = await Read(sensor);
            Ensure(
                Py.Equal(now.GetValueOrDefault("checked"), Bool(true)),
                $"attribute_type(readings, 'NS') on {Py.Repr(sensor)} did not apply: {Py.Repr(now)}");
        }
    }

    private static HashSet<double> Numbers(AttributeValue? readings) =>
        [.. (readings?.NS ?? []).Select(v => double.Parse(v, CultureInfo.InvariantCulture))];

    private static ParameterizedStatement Mark(string table, string sensor, string kind) => new()
    {
        Statement = $"UPDATE \"{table}\" SET \"checked\" = true " +
            "WHERE \"sensor\" = ? AND attribute_type(\"readings\", ?)",
        Parameters = [S(sensor), S(kind)],
    };
}
