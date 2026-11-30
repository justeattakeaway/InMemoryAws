// Translated from behavioral/dynamodb/check_update_item_condition_orders_binary_attribute_as_unsigned_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-orders-binary-attribute-as-unsigned-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionOrdersBinaryAttributeAsUnsignedBytes
{
    private const string Check = "update-item-condition-orders-binary-attribute-as-unsigned-bytes";

    /// <summary>
    /// &lt;, &lt;=, &gt; and &gt;= on a stored Binary attribute compare bytes as unsigned values, a strict
    /// prefix ordering first; a holding comparison applies the update and a failing one changes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-orders-binary-attribute-as-unsigned-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-binorder-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("sig")));
        byte[] stored = [0x80, 0x01];
        await ddb.PutItemAsync(table, Item(("id", S("sig")), ("sig", B(stored)), ("mark", S("start"))));

        Task<UpdateItemResponse> Guarded(string condition, byte[] bound, string label) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET mark = :label",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":bound", B(bound)), (":label", S(label))),
        });

        async Task<string> Mark() => (await ddb.ConsistentItem(table, key))!["mark"].S;

        // 0x80 sorts above 0x7f only when bytes are unsigned; a stored value sorts after its own prefix.
        (string Condition, byte[] Bound, string Label)[] holding =
        [
            ("sig > :bound", [0x7f, 0xff], "gt-unsigned"),
            ("sig >= :bound", [0x80], "ge-prefix"),
            ("sig < :bound", [0x80, 0x01, 0x00], "lt-extension"),
            ("sig <= :bound", stored, "le-equal"),
            ("sig >= :bound", stored, "ge-equal"),
        ];
        (string Condition, byte[] Bound)[] failing =
        [
            ("sig < :bound", [0x7f, 0xff]),
            ("sig <= :bound", [0x80]),
            ("sig > :bound", [0x80, 0x01, 0x00]),
            ("sig >= :bound", [0x81]),
            ("sig < :bound", stored),
        ];
        foreach (var ((condition, bound, label), (badCondition, badBound)) in holding.Zip(failing))
        {
            await Guarded(condition, bound, label);
            var seen = await Mark();
            Ensure(
                seen == label,
                $"{Py.Repr(condition)} with {Py.Repr(bound)} against {Py.Repr(stored)} left mark {Py.Repr(seen)}, expected {Py.Repr(label)}");
            var got = (await Refusal(
                () => Guarded(badCondition, badBound, "must-not-land"),
                answer => $"the conditional update was expected to fail but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"{Py.Repr(badCondition)} with {Py.Repr(badBound)} against {Py.Repr(stored)} gave {Py.Repr(got)}, expected {Py.Repr(ConditionFailed)}");
            var after = await Mark();
            Ensure(after == label, $"the failed {Py.Repr(badCondition)} changed mark from {Py.Repr(label)} to {Py.Repr(after)}");
        }

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["sig"], B(stored)),
            $"the compared attribute read back as {Py.Repr(item["sig"])}, expected {Py.Repr(stored)}");
    }
}
