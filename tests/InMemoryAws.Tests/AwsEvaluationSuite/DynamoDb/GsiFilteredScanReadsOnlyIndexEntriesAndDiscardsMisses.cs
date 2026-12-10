// Translated from behavioral/dynamodb/check_gsi_filtered_scan_reads_only_index_entries_and_discards_misses.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gsi-filtered-scan-reads-only-index-entries-and-discards-misses</summary>
[Category("AwsEvaluationSuite")]
public sealed class GsiFilteredScanReadsOnlyIndexEntriesAndDiscardsMisses
{
    private const string Check = "gsi-filtered-scan-reads-only-index-entries-and-discards-misses";
    private const string Index = "by-zone";

    // Four rows carry the sparse index key; two of those and one unindexed row pass the filter.
    private static readonly Dictionary<string, AttributeValue>[] Rows =
    [
        Item(("rid", S("r1")), ("zone", S("north")), ("grade", N("7")), ("memo", S("kept-out"))),
        Item(("rid", S("r2")), ("zone", S("north")), ("grade", N("2"))),
        Item(("rid", S("r3")), ("zone", S("south")), ("grade", N("9")), ("memo", S("kept-out"))),
        Item(("rid", S("r4")), ("zone", S("south")), ("grade", N("1"))),
        Item(("rid", S("r5")), ("grade", N("8")), ("memo", S("base-only"))),
        Item(("rid", S("r6")), ("grade", N("3"))),
    ];

    /// <summary>
    /// A filtered Scan of a sparse GSI examines only the rows the index holds and returns just the
    /// matches with the index's projection, while the same filter on the base table also finds rows
    /// the index never held.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gsi-filtered-scan-reads-only-index-entries-and-discards-misses")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsi-filter-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("rid", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("rid", ScalarAttributeType.S),
                new AttributeDefinition("zone", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("zone", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = ["grade"] },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => ddb.DeleteTableAsync(table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var row in Rows)
        {
            await ddb.PutItemAsync(table, row);
        }

        // The index is eventually consistent: wait until it holds every row carrying its key.
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(120);
        while (true)
        {
            var indexed = await SeededTable.ScanAll(ddb, table, r => { r.ConsistentRead = null; r.IndexName = Index; });
            if (Ids(indexed.Items).SequenceEqual(["r1", "r2", "r3", "r4"]))
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"the index never held r1..r4; last scan saw {Py.Repr(Ids(indexed.Items))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        var (hits, count, scanned, _) = await SeededTable.ScanAll(ddb, table, r =>
        {
            r.ConsistentRead = null;
            r.IndexName = Index;
            Filter(r);
        });
        Ensure(
            Ids(hits).SequenceEqual(["r1", "r3"]),
            $"the filtered index scan returned rows {Py.Repr(Ids(hits))}, expected ['r1', 'r3']");
        Ensure(
            (count, scanned) == (2, 4),
            $"the filtered index scan reported Count/ScannedCount {Py.Repr((count, scanned))}, expected (2, 4)");
        var byId = hits.ToDictionary(it => it["rid"].S);
        foreach (var rid in new[] { "r1", "r3" })
        {
            var want = Rows[rid[1] - '1'].Where(e => e.Key != "memo").ToDictionary(e => e.Key, e => e.Value);
            Ensure(
                Py.Equal(byId[rid], want),
                $"index row {Py.Repr(rid)} came back as {Py.Repr(byId[rid])}, expected only the projection {Py.Repr(want)}");
        }

        var (@base, baseCount, baseScanned, _) = await SeededTable.ScanAll(ddb, table, Filter);
        Ensure(
            Ids(@base).SequenceEqual(["r1", "r3", "r5"]),
            $"the filtered base-table scan returned rows {Py.Repr(Ids(@base))}, expected ['r1', 'r3', 'r5']");
        Ensure(
            (baseCount, baseScanned) == (3, 6),
            $"the filtered base-table scan reported Count/ScannedCount {Py.Repr((baseCount, baseScanned))}, " +
            "expected (3, 6)");
    }

    private static void Filter(ScanRequest r)
    {
        r.FilterExpression = "grade > :floor";
        r.ExpressionAttributeValues = Item((":floor", N("5")));
    }

    private static List<string> Ids(List<Dictionary<string, AttributeValue>> items) => Sorted(items.Select(it => it["rid"].S));
}
