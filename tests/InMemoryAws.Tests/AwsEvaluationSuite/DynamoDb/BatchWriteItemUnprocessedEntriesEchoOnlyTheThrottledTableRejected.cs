// Translated from behavioral/dynamodb/check_batch_write_item_unprocessed_entries_echo_only_the_throttled_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-item-unprocessed-entries-echo-only-the-throttled-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteItemUnprocessedEntriesEchoOnlyTheThrottledTableRejected
{
    private const string Check = "batch-write-item-unprocessed-entries-echo-only-the-throttled-table-rejected";

    // About 150 write units per heavy put: a 1-WCU table and its burst run dry within a few calls.
    private static readonly string Body = new('w', 150 * 1024);
    private const int HeavyPerCall = 4;
    private const int LightPerCall = 2;
    private const int MaxCalls = 4;
    private const double ModeBudgetSeconds = 600.0;

    /// <summary>
    /// A BatchWriteItem spanning a drained 1-WCU table and an on-demand table answers 200 and
    /// returns, under the throttled table's name only, exactly the entries it did not write, verbatim.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchWriteItem.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/bp-switching-capacity-modes.html
    /// </summary>
    [Test]
    [KnownFidelityGap(FidelityGap.DynamoDbThroughput, "provisioned throughput is never enforced, so batches of ~150 KB items against a 1-WCU table leave nothing unprocessed")]
    [DisplayName("dynamodb.batch-write-item-unprocessed-entries-echo-only-the-throttled-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var openTable = await NewTable(ctx, ddb, "ondemand", provisioned: false);
        var tight = await NewTable(ctx, ddb, "onewcu", provisioned: true);

        var sentHeavy = new Dictionary<string, Dictionary<string, AttributeValue>>(StringComparer.Ordinal);
        var sentLight = new List<string>();
        Dictionary<string, List<WriteRequest>>? residue = null;
        for (var call = 0; call < MaxCalls; call++)
        {
            var heavy = Enumerable.Range(0, HeavyPerCall).Select(s => Heavy(call, s)).ToList();
            var light = Enumerable.Range(0, LightPerCall).Select(s => Light(call, s)).ToList();
            foreach (var i in heavy)
            {
                sentHeavy[i["pk"].S] = i;
            }

            sentLight.AddRange(light.Select(i => i["pk"].S));
            var output = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new()
                {
                    [tight] = SeededTable.Puts(heavy),
                    [openTable] = SeededTable.Puts(light),
                },
            });
            var leftOver = output.UnprocessedItems ?? [];
            Ensure(
                leftOver.Keys.All(name => name == tight),
                $"call {call}: UnprocessedItems named tables {Py.Repr(Sorted(leftOver.Keys))}; only the " +
                "1-WCU table can run out of capacity");
            if (leftOver.Count > 0)
            {
                residue = leftOver;
                break;
            }
        }

        Ensure(
            residue is not null,
            $"{MaxCalls} calls each putting {HeavyPerCall} ~150 KB items into a table " +
            "provisioned at 1 WCU left nothing unprocessed; the write capacity was never enforced");

        var entries = residue[tight];
        Ensure(
            entries.All(e => e.PutRequest is not null && e.DeleteRequest is null),
            $"unprocessed entries carried request kinds {Py.Repr(entries.Select(e => Sorted(BotoWriteRequest(e).Keys)).ToList())}; " +
            "only PutRequest entries were sent");
        var echoed = entries.Select(e => e.PutRequest.Item).ToList();
        var echoedKeys = echoed.Select(i => i["pk"].S).ToList();
        Ensure(echoedKeys.Count == echoedKeys.Distinct().Count(), $"an entry came back twice: {Py.Repr(echoedKeys)}");
        var unknown = echoedKeys.Where(k => !sentHeavy.ContainsKey(k)).ToList();
        Ensure(unknown.Count == 0, $"UnprocessedItems held keys that were never sent: {Py.Repr(unknown)}");
        var altered = echoed.Where(i => !Py.Equal(i, sentHeavy[i["pk"].S])).Select(i => i["pk"].S).ToList();
        Ensure(altered.Count == 0, $"unprocessed entries differ from the request entries sent: {Py.Repr(altered)}");

        // Reading 150 KB items at 1 RCU would throttle, so reads wait for on-demand capacity.
        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = tight, BillingMode = BillingMode.PAY_PER_REQUEST });
        await WaitOnDemand(ctx, ddb, tight);

        var lostLight = new List<string>();
        foreach (var k in sentLight)
        {
            if (await Stored(ddb, openTable, k) is null)
            {
                lostLight.Add(k);
            }
        }

        Ensure(lostLight.Count == 0, $"on-demand table entries were not written: {Py.Repr(lostLight)}");
        var writtenWithheld = new List<string>();
        foreach (var k in echoedKeys)
        {
            if (await Stored(ddb, tight, k) is not null)
            {
                writtenWithheld.Add(k);
            }
        }

        Ensure(writtenWithheld.Count == 0, $"entries reported unprocessed were written anyway: {Py.Repr(writtenWithheld)}");
        var processed = Sorted(sentHeavy.Keys.Except(echoedKeys));
        var wrong = await NotAsSent(ddb, tight, processed, sentHeavy);
        Ensure(wrong.Count == 0, $"entries not reported unprocessed are missing or altered: {Py.Repr(wrong)}");

        // The residue map is itself a valid request; with capacity it is accepted whole.
        var again = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = residue });
        Ensure(
            again.UnprocessedItems is { Count: 0 },
            $"resending the residue on demand left {again.UnprocessedItems?.GetValueOrDefault(tight)?.Count ?? 0}" +
            " entries unprocessed");
        var missing = await NotAsSent(ddb, tight, echoedKeys, sentHeavy);
        Ensure(missing.Count == 0, $"resent entries are missing or altered after the resend: {Py.Repr(missing)}");
    }

    private static async Task<string> NewTable(FidelityContext ctx, IAmazonDynamoDB ddb, string label, bool provisioned)
    {
        var name = FidelityContext.UniqueName($"sim2real-bwecho-{label}-");
        var spec = new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        };
        if (provisioned)
        {
            spec.ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 };
        }
        else
        {
            spec.BillingMode = BillingMode.PAY_PER_REQUEST;
        }

        await ddb.CreateTableAsync(spec);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 150);
        return name;
    }

    private static string Seq(int call, int slot) => (call * 10 + slot).ToString(CultureInfo.InvariantCulture);

    private static Dictionary<string, AttributeValue> Heavy(int call, int slot) =>
        Item(("pk", S($"heavy-{call}-{slot}")), ("seq", N(Seq(call, slot))), ("tag", B([(byte)call, (byte)slot, 255])), ("body", S(Body)));

    private static Dictionary<string, AttributeValue> Light(int call, int slot) =>
        Item(("pk", S($"light-{call}-{slot}")), ("seq", N(Seq(call, slot))));

    private static Task<Dictionary<string, AttributeValue>?> Stored(IAmazonDynamoDB ddb, string table, string pk) =>
        ddb.ConsistentItem(table, Item(("pk", S(pk))));

    private static async Task<List<string>> NotAsSent(
        IAmazonDynamoDB ddb, string table, List<string> keys, Dictionary<string, Dictionary<string, AttributeValue>> sent)
    {
        var wrong = new List<string>();
        foreach (var k in keys)
        {
            if (!Py.Equal(await Stored(ddb, table, k), sent[k]))
            {
                wrong.Add(k);
            }
        }

        return wrong;
    }

    /// <summary>Poll until the table reports PAY_PER_REQUEST and ACTIVE; raise at the deadline.</summary>
    private static async Task WaitOnDemand(FidelityContext ctx, IAmazonDynamoDB ddb, string table)
    {
        var cap = Cap(ctx, ModeBudgetSeconds, 120.0, 5.0);
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(cap);
        var pause = 2.0;
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var last = (desc.TableStatus?.Value, desc.BillingModeSummary?.BillingMode?.Value);
            if (last == ("ACTIVE", "PAY_PER_REQUEST"))
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table not ACTIVE on demand within {cap:0}s; last {Py.Repr(last)}");
            }

            // The mode switch takes minutes; back off to keep the read count small.
            await FidelityTime.Delay(TimeSpan.FromSeconds(pause));
            pause = Math.Min(pause * 2, 15.0);
        }
    }
}
