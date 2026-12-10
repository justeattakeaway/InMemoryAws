// Translated from behavioral/dynamodb/check_gsi_filtered_scan_examines_every_index_entry_and_bills_like_the_unfiltered_scan.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.gsi-filtered-scan-examines-every-index-entry-and-bills-like-the-unfiltered-scan</summary>
[Category("AwsEvaluationSuite")]
public sealed class GsiFilteredScanExaminesEveryIndexEntryAndBillsLikeTheUnfilteredScan
{
    private const string Check = "gsi-filtered-scan-examines-every-index-entry-and-bills-like-the-unfiltered-scan";
    private const string Index = "by-colour";

    // pk -> colour; the two items without a colour stay out of the sparse index.
    private static readonly (string Pk, string? Colour)[] Estate =
    [
        ("item-a", "red"),
        ("item-b", "red"),
        ("item-c", "blue"),
        ("item-d", "green"),
        ("item-e", null),
        ("item-f", null),
    ];

    private static readonly HashSet<string> Indexed = [.. Estate.Where(e => e.Colour is not null).Select(e => e.Pk)];
    private static readonly HashSet<string> Red = [.. Estate.Where(e => e.Colour == "red").Select(e => e.Pk)];

    // About 3 KB per indexed item: the four index entries span more 4 KB read units than the two matches.
    private static readonly string Pad = new('p', 3000);

    /// <summary>
    /// A Scan of a sparse global secondary index with a FilterExpression still examines every
    /// index entry (ScannedCount), returns only the matches, and consumes exactly the index read
    /// capacity of the same Scan without a filter, more than reading the matches alone costs.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.gsi-filtered-scan-examines-every-index-entry-and-bills-like-the-unfiltered-scan")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsiscan-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("pk", ScalarAttributeType.S),
                new AttributeDefinition("colour", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("colour", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var n = 0;
        foreach (var (pk, colour) in Estate.OrderBy(e => e.Pk, StringComparer.Ordinal))
        {
            var item = Item(("pk", S(pk)), ("n", N((n++).ToString(CultureInfo.InvariantCulture))));
            if (colour is not null)
            {
                item["colour"] = S(colour);
                item["pad"] = S(Pad);
            }

            await ddb.PutItemAsync(table, item);
        }

        var all = Estate.Select(e => e.Pk).ToHashSet();
        var @base = await ddb.ScanAsync(new ScanRequest { TableName = table, ConsistentRead = true });
        Ensure(
            @base.Count == 6 && @base.ScannedCount == 6 && Pks(@base.Items).SetEquals(all),
            $"base-table scan saw Count={Py.Repr(@base.Count)} ScannedCount={Py.Repr(@base.ScannedCount)} " +
            $"items={Py.Repr(Sorted(Pks(@base.Items)))}, expected all six items");

        Task<ScanResponse> ScanIndex(Action<ScanRequest>? extra = null)
        {
            var request = new ScanRequest { TableName = table, IndexName = Index, ReturnConsumedCapacity = ReturnConsumedCapacity.INDEXES };
            extra?.Invoke(request);
            return ddb.ScanAsync(request);
        }

        var plain = await Until(() => ScanIndex(), r => Pks(r.Items).SetEquals(Indexed), "the unfiltered index scan", Show);
        Ensure(
            plain.Count == 4 && plain.ScannedCount == 4,
            $"unfiltered index scan reported Count={Py.Repr(plain.Count)} " +
            $"ScannedCount={Py.Repr(plain.ScannedCount)}, expected 4 and 4 (the two uncoloured items are " +
            "not in the sparse index)");
        var plainCap = plain.ConsumedCapacity;
        var indexCap = plainCap?.GlobalSecondaryIndexes?.GetValueOrDefault(Index)?.CapacityUnits ?? 0;
        Ensure(indexCap > 0, $"the index scan charged the index nothing: {Py.Repr(Shown(plainCap))}");

        var red = await Until(
            () => ScanIndex(r =>
            {
                r.FilterExpression = "colour = :c";
                r.ExpressionAttributeValues = Item((":c", S("red")));
            }),
            r => r.ScannedCount == 4,
            "the filtered index scan",
            Show);
        Ensure(
            Pks(red.Items).SetEquals(Red) && red.Count == 2,
            $"filter colour=red returned {Py.Repr(Sorted(Pks(red.Items)))} with Count={Py.Repr(red.Count)}, " +
            $"expected {Py.Repr(Sorted(Red))} and 2");
        Ensure(
            red.ScannedCount == 4,
            $"filtered index scan examined {Py.Repr(red.ScannedCount)} entries, expected every one of 4");
        Ensure(
            Py.Equal(Shown(red.ConsumedCapacity), Shown(plainCap)),
            $"filtered index scan consumed {Py.Repr(Shown(red.ConsumedCapacity))}, unfiltered consumed " +
            $"{Py.Repr(Shown(plainCap))}; the filter must not change the capacity read");

        var matches = await Until(
            () => ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = Index,
                KeyConditionExpression = "colour = :c",
                ExpressionAttributeValues = Item((":c", S("red"))),
                ReturnConsumedCapacity = ReturnConsumedCapacity.INDEXES,
            }),
            r => Pks(r.Items).SetEquals(Red),
            "the index query for the matches",
            r => Py.Repr(r.Items));
        var matchCap = matches.ConsumedCapacity.GlobalSecondaryIndexes[Index].CapacityUnits ?? 0;
        var redCap = red.ConsumedCapacity.GlobalSecondaryIndexes[Index].CapacityUnits ?? 0;
        Ensure(
            redCap > matchCap && matchCap > 0,
            $"filtered index scan charged the index {Py.Repr(redCap)} units and reading only the two " +
            $"matching entries charged {Py.Repr(matchCap)}; the filtered scan must bill the discarded " +
            "entries too, so it must cost strictly more");

        var none = await Until(
            () => ScanIndex(r =>
            {
                r.FilterExpression = "n > :big";
                r.ExpressionAttributeValues = Item((":big", N("100")));
            }),
            r => r.ScannedCount == 4,
            "the never-matching index scan",
            Show);
        Ensure(
            none.Items is { Count: 0 } && none.Count == 0,
            $"a filter no entry satisfies returned {Py.Repr(none.Items)} with Count={Py.Repr(none.Count)}");
        Ensure(
            Py.Equal(Shown(none.ConsumedCapacity), Shown(plainCap)),
            $"never-matching index scan consumed {Py.Repr(Shown(none.ConsumedCapacity))}, unfiltered consumed " +
            $"{Py.Repr(Shown(plainCap))}; discarding every entry still reads them all");
    }

    private static HashSet<string> Pks(List<Dictionary<string, AttributeValue>>? items) =>
        [.. (items ?? []).Select(item => item["pk"].S)];

    private static string Show(ScanResponse r) =>
        $"Count={r.Count} ScannedCount={r.ScannedCount} items={Py.Repr(Sorted(Pks(r.Items)))} ConsumedCapacity={Py.Repr(Shown(r.ConsumedCapacity))}";

    /// <summary>Repeat <paramref name="read"/> until <paramref name="done"/>(result); index reads converge after the base writes.</summary>
    private static async Task<T> Until<T>(Func<Task<T>> read, Func<T, bool> done, string what, Func<T, string> show, double budgetSeconds = 90.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var result = await read();
            if (done(result))
            {
                return result;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"{what} never converged within {budgetSeconds:0.0}s; last answer {show(result)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
