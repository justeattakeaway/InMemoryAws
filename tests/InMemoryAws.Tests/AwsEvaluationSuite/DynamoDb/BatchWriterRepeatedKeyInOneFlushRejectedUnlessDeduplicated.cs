// Translated from behavioral/dynamodb/check_batch_writer_repeated_key_in_one_flush_rejected_unless_deduplicated.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-writer-repeated-key-in-one-flush-rejected-unless-deduplicated</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriterRepeatedKeyInOneFlushRejectedUnlessDeduplicated
{
    private const string Check = "batch-writer-repeated-key-in-one-flush-rejected-unless-deduplicated";
    private const int Spread = 60; // distinct keys: three flushes of at most 25 requests each

    /// <summary>
    /// A BatchWriter flush that repeats a key is refused whole with ValidationException; with
    /// overwrite_by_pkeys the same writes, across several flushes, all land with the last value.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-writer-repeated-key-in-one-flush-rejected-unless-deduplicated")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bwriter-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        List<Dictionary<string, AttributeValue>> clashing = [Record("twice", 1), Record("bystander", 1), Record("twice", 2)];
        var (code, message) = (await Refusal(
            async () => { await Write(ddb, table, clashing, dedupe: null); return "done"; },
            outcome => $"the write was expected to be refused, yet it went through: {outcome}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", "Provided list of item keys contains duplicates"),
            $"a flush repeating one key was refused with {Py.Repr(code)}: {Py.Repr(message)}");
        var afterRefusal = await Stored(ddb, table);
        Ensure(afterRefusal.Count == 0, $"a refused flush must store none of its puts, found {Py.Repr(afterRefusal)}");

        // The refused records again, with only deduplication by the key turned on.
        await Write(ddb, table, clashing, dedupe: ["pk"]);
        var resent = await Stored(ddb, table);
        Ensure(
            Py.Equal(resent, new Dictionary<string, string> { ["twice"] = "2", ["bystander"] = "1" }),
            $"the deduplicated resend stored {Py.Repr(resent)}, expected twice=2 and bystander=1");

        // Each key is put twice in a row; deduplication keeps only the later put in the buffer.
        var keys = Enumerable.Range(0, Spread).Select(n => "key-" + n.ToString("000", CultureInfo.InvariantCulture))
            .Concat(["twice", "bystander"]).ToList();
        var records = new List<Dictionary<string, AttributeValue>>();
        foreach (var key in keys)
        {
            records.Add(Record(key, 1));
            records.Add(Record(key, 2));
        }

        await Write(ddb, table, records, dedupe: ["pk"]);

        var stored = await Stored(ddb, table);
        Ensure(
            stored.Keys.ToHashSet().SetEquals(keys),
            $"{stored.Count} keys stored, expected {keys.Count}; missing " +
            $"{Py.Repr(Sorted(keys.Except(stored.Keys)))}, extra {Py.Repr(Sorted(stored.Keys.Except(keys)))}");
        var stale = stored.Where(kv => kv.Value != "2").ToDictionary(kv => kv.Key, kv => kv.Value);
        Ensure(stale.Count == 0, $"keys kept an earlier put instead of the last one: {Py.Repr(stale)}");
    }

    private static Dictionary<string, AttributeValue> Record(string key, int round) =>
        Item(("pk", S(key)), ("round", N(round.ToString(CultureInfo.InvariantCulture))));

    /// <summary>
    /// boto3's <c>BatchWriter(table, ddb, overwrite_by_pkeys=dedupe)</c>: puts buffer up, a put
    /// replaces a buffered one with the same <paramref name="dedupe"/> key, and each 25 buffered
    /// requests (then the rest, on exit) go as one BatchWriteItem, whose unprocessed items rejoin the buffer.
    /// </summary>
    private static async Task Write(IAmazonDynamoDB ddb, string table, List<Dictionary<string, AttributeValue>> records, string[]? dedupe)
    {
        const int flushAmount = 25;
        var buffer = new List<WriteRequest>();

        async Task Flush()
        {
            var send = buffer.Take(flushAmount).ToList();
            buffer.RemoveRange(0, send.Count);
            var response = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new() { [table] = send } });
            if (response.UnprocessedItems?.GetValueOrDefault(table) is { Count: > 0 } unprocessed)
            {
                buffer.AddRange(unprocessed);
            }
        }

        foreach (var record in records)
        {
            if (dedupe is not null)
            {
                buffer.RemoveAll(r => dedupe.All(k => Py.Equal(r.PutRequest.Item.GetValueOrDefault(k), record.GetValueOrDefault(k))));
            }

            buffer.Add(new WriteRequest { PutRequest = new PutRequest { Item = record } });
            if (buffer.Count >= flushAmount)
            {
                await Flush();
            }
        }

        while (buffer.Count > 0)
        {
            await Flush();
        }
    }

    private static async Task<Dictionary<string, string>> Stored(IAmazonDynamoDB ddb, string table)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, AttributeValue>? start = null;
        do
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true, ExclusiveStartKey = start });
            foreach (var item in page.Items)
            {
                found[item["pk"].S] = item["round"].N;
            }

            start = page.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (start is not null);

        return found;
    }
}
