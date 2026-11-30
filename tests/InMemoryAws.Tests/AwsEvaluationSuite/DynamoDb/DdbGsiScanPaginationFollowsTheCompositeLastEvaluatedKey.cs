// Translated from behavioral/dynamodb/check_ddb_gsi_scan_pagination_follows_the_composite_last_evaluated_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-scan-pagination-follows-the-composite-last-evaluated-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiScanPaginationFollowsTheCompositeLastEvaluatedKey
{
    private const string Check = "ddb-gsi-scan-pagination-follows-the-composite-last-evaluated-key";

    /// <summary>
    /// A Limit=7 Scan of twenty items takes three pages; every LastEvaluatedKey is exactly the last item's
    /// ContentId and TaskId, and following the keys returns each item once, so a partition-only token fails.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-scan-pagination-follows-the-composite-last-evaluated-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-page-");
        await Seed(ctx, name);
        const int limit = 7;

        var seen = new List<(string, string)>();
        var tokens = new List<(Dictionary<string, AttributeValue> Token, (string, string)? LastKey)>();
        var pageCounts = new List<int>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.ScanAsync(new ScanRequest { TableName = name, Limit = limit, ExclusiveStartKey = start, ConsistentRead = true });
            pageCounts.Add(page.Count ?? 0);
            Ensure(page.Count <= limit, $"page {pageCounts.Count} returned {Py.Repr(page.Count)} items under Limit={limit}");
            (string, string)? lastKey = null;
            foreach (var item in page.Items ?? [])
            {
                seen.Add((item["ContentId"].S, item["TaskId"].S));
                lastKey = (item["ContentId"].S, item["TaskId"].S);
            }

            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                break;
            }

            tokens.Add((new Dictionary<string, AttributeValue>(start), lastKey));
            Ensure(pageCounts.Count <= Records.Count, $"paging did not terminate: page counts so far {Py.Repr(pageCounts)}");
        }

        var expectedPages = (Records.Count + limit - 1) / limit;
        Ensure(
            pageCounts.Count == expectedPages,
            $"a Limit={limit} walk of {Records.Count} items took {pageCounts.Count} pages " +
            $"({Py.Repr(pageCounts)}), expected {expectedPages}");
        Ensure(pageCounts.Sum() == Records.Count, $"the pages returned {pageCounts.Sum()} items in total, expected {Records.Count}");
        Ensure(
            seen.Order().SequenceEqual(Records.Select(r => (r.ContentId, r.TaskId)).Order()),
            $"the paged walk collected {KeysRepr(seen)}, expected every seeded key exactly once");
        Ensure(seen.Distinct().Count() == seen.Count, $"the paged walk returned a key twice: {KeysRepr(seen)}");
        foreach (var (token, lastKey) in tokens)
        {
            Ensure(
                token.Keys.Order(StringComparer.Ordinal).SequenceEqual(["ContentId", "TaskId"]),
                $"LastEvaluatedKey is {Py.Repr(token)}; on a composite-key table it must name BOTH key " +
                "attributes and nothing else, or it cannot be fed back as an ExclusiveStartKey");
            Ensure(
                (token["ContentId"].S, token["TaskId"].S) == lastKey,
                $"LastEvaluatedKey {Py.Repr(token)} does not name the last item the page returned " +
                $"({(lastKey is { } k ? $"({Py.Repr(k.Item1)}, {Py.Repr(k.Item2)})" : "None")})");
        }
    }

    private static string KeysRepr(IEnumerable<(string ContentId, string TaskId)> keys) =>
        "[" + string.Join(", ", keys.Order().Select(k => $"({Py.Repr(k.ContentId)}, {Py.Repr(k.TaskId)})")) + "]";
}
