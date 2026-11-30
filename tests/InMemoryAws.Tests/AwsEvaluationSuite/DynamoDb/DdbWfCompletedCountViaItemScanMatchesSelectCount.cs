// Translated from behavioral/dynamodb/check_ddb_wf_completed_count_via_item_scan_matches_select_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-completed-count-via-item-scan-matches-select-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfCompletedCountViaItemScanMatchesSelectCount
{
    private const string Check = "ddb-wf-completed-count-via-item-scan-matches-select-count";

    /// <summary>
    /// A filtered Scan with Select=COUNT and one returning items agree on Count and ScannedCount.
    /// Both are evaluations of one FilterExpression, so a separate count shortcut would diverge.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-completed-count-via-item-scan-matches-select-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-two-");
        void Filter(ScanRequest r)
        {
            r.FilterExpression = "#s = :want";
            r.ExpressionAttributeNames = Names(("#s", "status"));
            r.ExpressionAttributeValues = Item((":want", S("completed")));
        }

        var countRequest = new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true };
        Filter(countRequest);
        var counted = await ddb.ScanAsync(countRequest);
        var paged = await ScanAll(ddb, name, r =>
        {
            r.Select = Select.ALL_ATTRIBUTES;
            Filter(r);
        });
        var items = paged.Items;
        var scanned = paged.Scanned;

        Ensure(
            items.Count == counted.Count,
            $"the item route returned {items.Count} matching items while Select=COUNT reported " +
            $"{counted.Count}; the two routes evaluate one filter and must agree");
        Ensure(
            scanned == counted.ScannedCount,
            $"the item route examined {scanned} items while Select=COUNT reported ScannedCount " +
            $"{counted.ScannedCount}; both must count the whole table");
        List<string> want = [.. Rows.Where(r => r.Status == "completed").Select(r => r.Id).Order(StringComparer.Ordinal)];
        Ensure(
            Ids(items).SequenceEqual(want),
            $"the item route matched {Py.Repr(Ids(items))}, expected {Py.Repr(want)}");
        foreach (var item in items)
        {
            Ensure(
                item["status"].S == "completed",
                $"item {Py.Repr(item["id"].S)} came back with status {Py.Repr(item["status"].S)} through a " +
                "filter for 'completed'");
        }
    }
}
