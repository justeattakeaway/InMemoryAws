// Translated from behavioral/dynamodb/check_batch_writer_flush_with_oversized_put_rejected_earlier_flush_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-writer-flush-with-oversized-put-rejected-earlier-flush-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriterFlushWithOversizedPutRejectedEarlierFlushKept
{
    private const string Check = "batch-writer-flush-with-oversized-put-rejected-earlier-flush-kept";
    private const int FlushAmount = 25; // requests per BatchWriteItem the writer sends
    private const int ItemLimit = 400 * 1024; // the largest item DynamoDB stores, in bytes
    private const string HeavyKey = "late-heavy";

    /// <summary>
    /// A BatchWriter flush holding one put over 400 KB is refused whole with ValidationException and
    /// raises out of the writer; the flush before it stays stored, and the same flush trimmed lands.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_BatchWriteItem.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-writer-flush-with-oversized-put-rejected-earlier-flush-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bwbig-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var early = Enumerable.Range(0, FlushAmount).Select(n => Record("early-" + n.ToString("00", CultureInfo.InvariantCulture), "small")).ToList();
        var lateSmall = Enumerable.Range(0, FlushAmount - 1).Select(n => Record("late-" + n.ToString("00", CultureInfo.InvariantCulture), "small")).ToList();
        var oversized = Record(HeavyKey, new string('x', ItemLimit + 1024));
        // The oversized put is the request that fills the second buffer, so it rides that flush.
        var (code, message) = await RefusedWith(
            async () =>
            {
                await WriteAll(ddb, table, [.. early, .. lateSmall, oversized]);
                return "None";
            },
            result => $"the writer was expected to raise a refusal, it returned {result}");
        Ensure(
            (code, message) == ("ValidationException", "Item size has exceeded the maximum allowed size"),
            $"the flush holding an oversized put was refused with {Py.Repr(code)}: {Py.Repr(message)}");

        var afterRefusal = await Keys(ddb, table);
        var earlyKeys = early.Select(r => r["pk"].S).ToHashSet(StringComparer.Ordinal);
        Ensure(
            earlyKeys.SetEquals(afterRefusal.Keys),
            $"after the refusal the table holds {Py.Repr(Sorted(afterRefusal.Keys))}; expected exactly the " +
            $"{earlyKeys.Count} puts of the first flush and none of the refused one");

        // The same second flush with the heavy put trimmed well under the limit.
        var trimmed = Record(HeavyKey, new string('x', 1024));
        await WriteAll(ddb, table, [.. lateSmall, trimmed]);
        var final = await Keys(ddb, table);
        var wanted = earlyKeys.Concat(lateSmall.Select(r => r["pk"].S)).Append(HeavyKey).ToHashSet(StringComparer.Ordinal);
        Ensure(
            wanted.SetEquals(final.Keys),
            $"after the trimmed resend the table is missing {Py.Repr(Sorted(wanted.Except(final.Keys)))} and has " +
            $"extra {Py.Repr(Sorted(final.Keys.Except(wanted)))}");
        Ensure(
            final[HeavyKey] == 1024,
            $"the trimmed put stored a body of {final[HeavyKey]} characters, expected 1024");
    }

    private static Task WriteAll(IAmazonDynamoDB ddb, string table, List<Dictionary<string, AttributeValue>> records) =>
        DynamoDbBotoBatchWriter.Use(
            ddb,
            table,
            async writer =>
            {
                foreach (var record in records)
                {
                    await writer.PutItem(record);
                }
            },
            flushAmount: FlushAmount);

    private static Dictionary<string, AttributeValue> Record(string key, string body) => Item(("pk", S(key)), ("body", S(body)));

    private static async Task<Dictionary<string, int>> Keys(IAmazonDynamoDB ddb, string table) =>
        (await SeededTable.ScanAll(ddb, table)).Items.ToDictionary(item => item["pk"].S, item => item["body"].S.Length, StringComparer.Ordinal);
}
