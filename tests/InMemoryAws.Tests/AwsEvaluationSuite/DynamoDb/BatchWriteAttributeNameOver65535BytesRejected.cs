// Translated from behavioral/dynamodb/check_batch_write_attribute_name_over_65535_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-write-attribute-name-over-65535-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchWriteAttributeNameOver65535BytesRejected
{
    private const string Check = "batch-write-attribute-name-over-65535-bytes-rejected";
    private const int LimitBytes = 65535;

    /// <summary>
    /// A BatchWriteItem attribute name may be 65535 bytes of UTF-8 and is stored as written; one
    /// byte more refuses the whole batch, counted in bytes rather than characters, and writes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-write-attribute-name-over-65535-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddbattr-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var atLimit = new string('n', LimitBytes);
        var accepted = await ddb.BatchWriteItemAsync(Put(table, Item(("pk", S("at-limit")), (atLimit, S("kept")))));
        Ensure(
            (accepted.UnprocessedItems?.Count ?? 0) == 0,
            $"the at-limit put came back unprocessed: {Py.Repr(accepted.UnprocessedItems)}");
        var item = await ddb.ConsistentItem(table, Item(("pk", S("at-limit"))));
        Ensure(item is not null, "the item written with a 65535-byte attribute name is not readable");
        var names = item.Keys.Select(k => Encoding.UTF8.GetByteCount(k)).Order().ToList();
        Ensure(names.SequenceEqual([2, LimitBytes]), $"stored attribute name sizes are {Py.Repr(names)}");
        Ensure(Py.Equal(item[atLimit], S("kept")), $"the long attribute holds {Py.Repr(item[atLimit])}");

        (string?, string?) expected = (
            "ValidationException",
            $"Attribute name is too large, must be less than {LimitBytes + 1} bytes");
        var oneOver = new string('n', LimitBytes + 1);
        var got = (await Refusal(
            () => ddb.BatchWriteItemAsync(Put(table, Item(("pk", S("one-over")), (oneOver, S("dropped"))))),
            answer => $"expected the batch to be refused, but it was accepted: {answer}")).CodeAndMessage();
        Ensure(got == expected, $"a 65536-byte attribute name was refused with {Py.Repr(got)}");

        // 32768 two-byte characters: under the limit in characters, one byte over it in bytes.
        var wide = new string('é', (LimitBytes + 1) / 2);
        got = (await Refusal(
            () => ddb.BatchWriteItemAsync(Put(
                table,
                Item(("pk", S("companion")), ("note", S("legal"))),
                Item(("pk", S("wide")), (wide, S("dropped"))))),
            answer => $"expected the batch to be refused, but it was accepted: {answer}")).CodeAndMessage();
        Ensure(got == expected, $"a 65536-byte name of 32768 characters was refused with {Py.Repr(got)}");

        foreach (var key in new[] { "one-over", "companion", "wide" })
        {
            var left = await ddb.ConsistentItem(table, Item(("pk", S(key))));
            Ensure(left is null, $"a refused batch still wrote item {Py.Repr(key)}: {Py.Repr(left)}");
        }

        var count = (await ddb.ScanAsync(new ScanRequest { TableName = table, Select = Select.COUNT, ConsistentRead = true })).Count;
        Ensure(count == 1, $"the table holds {count} items after the refusals, expected only the 1 at the limit");
    }

    private static BatchWriteItemRequest Put(string table, params Dictionary<string, AttributeValue>[] items) => new()
    {
        RequestItems = new()
        {
            [table] = [.. items.Select(item => new WriteRequest { PutRequest = new PutRequest { Item = item } })],
        },
    };
}
