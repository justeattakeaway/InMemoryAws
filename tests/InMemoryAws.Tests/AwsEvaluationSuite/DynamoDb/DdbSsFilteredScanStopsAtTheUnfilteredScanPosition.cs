// Translated from behavioral/dynamodb/check_ddb_ss_filtered_scan_stops_at_the_unfiltered_scan_position.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-filtered-scan-stops-at-the-unfiltered-scan-position</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsFilteredScanStopsAtTheUnfilteredScanPosition
{
    private const string Check = "ddb-ss-filtered-scan-stops-at-the-unfiltered-scan-position";

    /// <summary>
    /// A Limit=2 filtered scan returns the unfiltered page's LastEvaluatedKey even when that item is filtered out.
    /// The key names the last item examined, so resuming from it covers the remaining items exactly once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-filtered-scan-stops-at-the-unfiltered-scan-position")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "pos");
        var plain = await ddb.ScanAsync(new ScanRequest { TableName = name, Limit = 2, ConsistentRead = true });
        Ensure(
            (plain.Count, plain.ScannedCount) == (2, 2),
            $"an unfiltered Limit=2 scan reported Count {plain.Count} / ScannedCount " +
            $"{plain.ScannedCount}, expected 2 / 2");
        var lek = plain.LastEvaluatedKey;
        var last = plain.Items[^1];
        var lastKey = Item(("id", last["id"]), ("timestamp", last["timestamp"]));
        Ensure(
            Py.Equal(lek, lastKey),
            $"the unfiltered page's LastEvaluatedKey is {Py.Repr(lek)}, expected exactly the key of its last " +
            $"item {Py.Repr(lastKey)}");

        // Filter out exactly the status the second examined item carries, so that item is examined
        // but not returned.
        var dropped = last["status"].S;
        void Flt(ScanRequest r)
        {
            r.FilterExpression = "#s <> :x";
            r.ExpressionAttributeNames = Names(("#s", "status"));
            r.ExpressionAttributeValues = Item((":x", S(dropped)));
        }

        var filteredRequest = new ScanRequest { TableName = name, Limit = 2, ConsistentRead = true };
        Flt(filteredRequest);
        var filtered = await ddb.ScanAsync(filteredRequest);
        List<string> want = [.. plain.Items.Where(i => i["status"].S != dropped).Select(i => i["id"].S)];
        List<string> filteredIds = [.. (filtered.Items ?? []).Select(i => i["id"].S)];
        Ensure(
            filteredIds.SequenceEqual(want),
            $"the filtered page returned {ListRepr(filteredIds)}, expected " +
            $"{ListRepr(want)} -- the first two examined items minus those with status {Py.Repr(dropped)}");
        Ensure(
            filtered.ScannedCount == 2,
            $"the filtered page examined {filtered.ScannedCount} items, expected 2 under Limit=2");
        Ensure(
            Py.Equal(filtered.LastEvaluatedKey, lek),
            $"the filtered page's LastEvaluatedKey is {Py.Repr(filtered.LastEvaluatedKey)}, expected " +
            $"the unfiltered page's {Py.Repr(lek)}: the position is the last item examined, not returned");

        var rest = await ScanAll(ddb, name, start: lek);
        List<string> seen = [.. plain.Items.Select(i => i["id"].S), .. rest.Items.Select(i => i["id"].S)];
        Ensure(
            seen.Order(StringComparer.Ordinal).SequenceEqual(AllIds) && seen.Count == Rows.Count,
            $"the first page plus the walk resumed from its key saw {Py.Repr(seen)}; expected every one of " +
            $"the {Rows.Count} ids exactly once");
        Ensure(
            (rest.Count, rest.Scanned) == (Rows.Count - 2, Rows.Count - 2),
            $"the resumed walk reported Count {rest.Count} / ScannedCount {rest.Scanned}, expected " +
            $"{Rows.Count - 2} each");
        var tail = await ScanAll(ddb, name, Flt, lek);
        Ensure(
            Ids(tail.Items).SequenceEqual(Ids(rest.Items.Where(i => i["status"].S != dropped))),
            $"the filtered walk resumed from the key returned {ListRepr(Ids(tail.Items))}, expected the unfiltered " +
            $"remainder minus status {Py.Repr(dropped)}");
    }
}
