// Translated from behavioral/dynamodb/check_transact_put_condition_value_map_key_length_bound_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.transact-put-condition-value-map-key-length-bound-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TransactPutConditionValueMapKeyLengthBoundRejected
{
    private const string Check = "transact-put-condition-value-map-key-length-bound-rejected";
    private const int LongestKey = 65535;

    /// <summary>
    /// A condition value whose map holds a 65535-character key is compared and can commit the Put;
    /// one with a 65536-character key refuses the whole transaction, so no member writes.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.transact-put-condition-value-map-key-length-bound-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-eavkey-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => WaitStatus(ddb, ctx, table, gone: true, delete: true));
        await WaitStatus(ddb, ctx, table, gone: false);

        var widest = new string('w', LongestKey);
        await ddb.PutItemAsync(table, Item(("pk", S("target")), ("doc", M((widest, S("alpha")))), ("version", N("1"))));

        static string Accepted(string answer) => $"the transaction was expected to be refused but committed: {answer}";

        // A value differing only in the map entry's content fails the condition, so the key is read.
        var refused = await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [GuardedPut(table, "target", "mismatch", 2, (widest, S("beta")))] }),
            Accepted);
        var reasons = (refused.CancellationReasons() ?? []).Select(r => r.Code).ToList();
        Ensure(
            refused.Code == "TransactionCanceledException" && reasons.SequenceEqual(["ConditionalCheckFailed"]),
            $"a non-matching 65535-character-key value gave {Py.Repr(refused.Code)} with reasons {Py.Repr(reasons)}: " +
            $"{Py.Repr(Clip(refused.Message))}");

        await ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest { TransactItems = [GuardedPut(table, "target", "matched", 2, (widest, S("alpha")))] });
        var item = await Read(ddb, table, "target");
        Ensure(item is not null, "the item vanished after a committed guarded Put");
        Ensure(
            Py.Equal(item.GetValueOrDefault("label"), S("matched")) && Py.Equal(item.GetValueOrDefault("version"), N("2")) && !item.ContainsKey("doc"),
            $"after the matching guarded Put the item is {Py.Repr(Sorted(item.Keys))} label={Py.Repr(item.GetValueOrDefault("label"))}");

        var over = new string('w', LongestKey + 1);
        var (code, message) = (await Refusal(
            () => ddb.TransactWriteItemsAsync(new TransactWriteItemsRequest
            {
                TransactItems =
                [
                    new TransactWriteItem { Put = new Put { TableName = table, Item = Item(("pk", S("bystander"))) } },
                    GuardedPut(table, "target", "too-wide", 3, (over, S("alpha"))),
                ],
            }),
            Accepted)).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", "Attribute name is too large, must be less than 65536 bytes"),
            $"a 65536-character key in a condition value gave {Py.Repr(code)}: {Py.Repr(Clip(message))}");

        Ensure(await Read(ddb, table, "bystander") is null, "the refused transaction still wrote its other Put");
        var after = await Read(ddb, table, "target");
        Ensure(
            after is not null && Py.Equal(after.GetValueOrDefault("label"), S("matched")) && Py.Equal(after.GetValueOrDefault("version"), N("2")),
            $"the refused transaction changed the guarded item: {Py.Repr(after)}");
    }

    private static string Clip(string? message) => (message ?? "")[..Math.Min(300, (message ?? "").Length)];

    /// <summary>The check's <c>_guarded_put</c>: a Put that replaces <paramref name="pk"/> only while its <c>doc</c> map equals <paramref name="expectedDoc"/>.</summary>
    private static TransactWriteItem GuardedPut(string table, string pk, string label, int version, params (string Name, AttributeValue Value)[] expectedDoc) => new()
    {
        Put = new Put
        {
            TableName = table,
            Item = Item(("pk", S(pk)), ("label", S(label)), ("version", N($"{version}"))),
            ConditionExpression = "#d = :expected",
            ExpressionAttributeNames = Names(("#d", "doc")),
            ExpressionAttributeValues = Item((":expected", M(expectedDoc))),
        },
    };

    private static Task<Dictionary<string, AttributeValue>?> Read(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));

    /// <summary>
    /// The check's <c>_wait_status</c> (and, with <paramref name="delete"/>, <c>_remove_table</c>): poll
    /// DescribeTable until the table is ACTIVE, or not found when <paramref name="gone"/>.
    /// </summary>
    private static async Task WaitStatus(IAmazonDynamoDB ddb, FidelityContext ctx, string table, bool gone, bool delete = false)
    {
        if (delete)
        {
            try
            {
                await ddb.DeleteTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
            }
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 20.0)));
        while (true)
        {
            string? status;
            try
            {
                status = (await ddb.DescribeTableAsync(table)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException) when (gone)
            {
                return;
            }

            if (!gone && status == "ACTIVE")
            {
                return;
            }

            Ensure(FidelityTime.UtcNow <= deadline, $"table {Py.Repr(table)} still {Py.Repr(status)} at the deadline");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
