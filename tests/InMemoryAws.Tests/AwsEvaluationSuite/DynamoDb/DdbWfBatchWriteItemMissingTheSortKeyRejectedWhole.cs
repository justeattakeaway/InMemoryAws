// Translated from behavioral/dynamodb/check_ddb_wf_batch_write_item_missing_the_sort_key_rejected_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-batch-write-item-missing-the-sort-key-rejected-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfBatchWriteItemMissingTheSortKeyRejectedWhole
{
    private const string Check = "ddb-wf-batch-write-item-missing-the-sort-key-rejected-whole";

    /// <summary>
    /// A BatchWriteItem whose one put lacks the timestamp sort key is rejected whole: none of its valid puts land.
    /// With the sort key restored the identical batch succeeds and every item is readable by its composite key.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-batch-write-item-missing-the-sort-key-rejected-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-bwk-");

        async Task<List<string>> StoredIds() => Ids((await ScanAll(ddb, name)).Items);

        // Positive control: a well-formed one-item batch on the same table is accepted.
        var control = Item(("id", S("ctl-000")), ("timestamp", S("2024-01-15T09:00:00Z")), ("workflowId", S("wf-control")), ("status", S("completed")));
        var resp = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new(StringComparer.Ordinal) { [name] = Puts([control]) } });
        Ensure(resp.UnprocessedItems is not { Count: > 0 }, $"the control batch left {Py.Repr(resp.UnprocessedItems)}");

        var items = Rows.Select(ItemOf).ToList();
        var broken = Rows.Select(ItemOf).ToList();
        broken[1].Remove("timestamp");
        var error = await FidelityContext.CaptureError(() => ddb.BatchWriteItemAsync(new BatchWriteItemRequest
        {
            RequestItems = new(StringComparer.Ordinal) { [name] = Puts(broken) },
        })) ?? throw Fail("the call SUCCEEDED; a put without the sort key must be rejected");
        Ensure(
            (error.Code, error.Message) == ("ValidationException", "The provided key element does not match the schema"),
            $"a batch whose second put lacks the sort key raised {ErrorRepr((error.Code, error.Message))}, expected " +
            "('ValidationException', 'The provided key element does not match the schema')");
        var stored = await StoredIds();
        Ensure(
            stored.SequenceEqual(["ctl-000"]),
            $"after the rejected batch the table holds {Py.Repr(stored)}, expected only the " +
            "control item -- the two valid puts in the rejected batch must not land");

        resp = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest { RequestItems = new(StringComparer.Ordinal) { [name] = Puts(items) } });
        Ensure(resp.UnprocessedItems is not { Count: > 0 }, $"the restored batch left {Py.Repr(resp.UnprocessedItems)} unprocessed");
        foreach (var item in items)
        {
            var got = (await ddb.GetItemAsync(new GetItemRequest
            {
                TableName = name,
                ConsistentRead = true,
                Key = Item(("id", item["id"]), ("timestamp", item["timestamp"])),
            })).Item;
            Ensure(Py.Equal(got, item), $"the restored batch's item {Py.Repr(item["id"].S)} reads back as {Py.Repr(got)}, expected {Py.Repr(item)}");
        }
    }
}
