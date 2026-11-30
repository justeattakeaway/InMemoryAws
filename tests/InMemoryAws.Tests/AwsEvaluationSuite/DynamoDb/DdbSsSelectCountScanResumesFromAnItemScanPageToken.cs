// Translated from behavioral/dynamodb/check_ddb_ss_select_count_scan_resumes_from_an_item_scan_page_token.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-select-count-scan-resumes-from-an-item-scan-page-token</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsSelectCountScanResumesFromAnItemScanPageToken
{
    private const string Check = "ddb-ss-select-count-scan-resumes-from-an-item-scan-page-token";

    /// <summary>
    /// A Select=COUNT scan started from an item scan's LastEvaluatedKey counts exactly the records after that page.
    /// The key is a table position independent of Select, so a caller can page items and count the remainder without re-reading it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-select-count-scan-resumes-from-an-item-scan-page-token")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "cnt");
        var first = await ddb.ScanAsync(new ScanRequest { TableName = name, Limit = 2, ConsistentRead = true });
        var token = first.LastEvaluatedKey;
        Ensure(
            token is { Count: > 0 } && first.Count == 2,
            $"a Limit=2 item scan of {Rows.Count} records returned Count {first.Count} and " +
            $"LastEvaluatedKey {Py.Repr(token)}, expected 2 items and a key");

        var counted = await ddb.ScanAsync(new ScanRequest { TableName = name, Select = Select.COUNT, ConsistentRead = true, ExclusiveStartKey = token });
        Ensure(
            (counted.Count, counted.ScannedCount) == (Rows.Count - 2, Rows.Count - 2),
            $"a COUNT scan resumed from the item page's key reported Count {counted.Count} / " +
            $"ScannedCount {counted.ScannedCount}, expected {Rows.Count - 2} each");
        // The response's keys, as boto3 would list them (ResponseMetadata aside).
        List<string> keys = ["Count", "ScannedCount"];
        if (counted.Items is not null)
        {
            keys.Add("Items");
        }

        if (counted.LastEvaluatedKey is not null)
        {
            keys.Add("LastEvaluatedKey");
        }

        Ensure(
            counted.Items is null && counted.LastEvaluatedKey is null,
            $"the resumed COUNT scan returned keys {Py.Repr(keys.Order(StringComparer.Ordinal).ToList())}; it must carry neither Items nor " +
            "a LastEvaluatedKey once the table is exhausted");

        var rest = await ScanAll(ddb, name, start: token);
        Ensure(
            rest.Items.Count == counted.Count,
            $"the item walk from the same key returned {rest.Items.Count} records, the COUNT scan " +
            $"{counted.Count}");
        Ensure(
            first.Items.Select(i => i["id"].S).Concat(rest.Items.Select(i => i["id"].S)).Order(StringComparer.Ordinal).SequenceEqual(AllIds),
            $"the first page {ListRepr(Ids(first.Items))} and the remainder {ListRepr(Ids(rest.Items))} do not partition " +
            $"the {Rows.Count} ids");

        var active = rest.Items.Count(i => i["status"].S == "active");
        var filtered = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            Select = Select.COUNT,
            ConsistentRead = true,
            ExclusiveStartKey = token,
            FilterExpression = "#s = :a",
            ExpressionAttributeNames = Names(("#s", "status")),
            ExpressionAttributeValues = Item((":a", S("active"))),
        });
        Ensure(
            (filtered.Count, filtered.ScannedCount) == (active, Rows.Count - 2),
            $"a filtered COUNT scan from the key reported Count {filtered.Count} / ScannedCount " +
            $"{filtered.ScannedCount}, expected {active} / {Rows.Count - 2}");
    }
}
