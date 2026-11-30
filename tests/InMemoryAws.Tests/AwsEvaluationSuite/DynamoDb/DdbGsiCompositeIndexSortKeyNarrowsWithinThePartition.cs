// Translated from behavioral/dynamodb/check_ddb_gsi_composite_index_sort_key_narrows_within_the_partition.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-composite-index-sort-key-narrows-within-the-partition</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiCompositeIndexSortKeyNarrowsWithinThePartition
{
    private const string Check = "ddb-gsi-composite-index-sort-key-narrows-within-the-partition";

    /// <summary>
    /// A GSI query adding the sort key returns a strict subset of the partition-only query, and the
    /// per-status subsets partition the partition exactly, with nothing lost or double-counted.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-composite-index-sort-key-narrows-within-the-partition")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-narrow-");
        await Seed(ctx, name);
        const string who = "user1@example.com";
        var expected = Records.Where(r => r.AssignedTo == who).ToList();
        var arrived = await PollIndexCount(ddb, name, "AssignedTo_TaskStatus", Records.Count);
        Ensure(
            arrived == Records.Count,
            $"the index held {arrived} of {Records.Count} items; nothing below grades until it drains");

        var partition = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = "AssignedTo_TaskStatus",
            KeyConditionExpression = "AssignedTo = :who",
            ExpressionAttributeValues = Item((":who", S(who))),
        });
        Ensure(
            partition.Count == expected.Count,
            $"the partition-only query for {Py.Repr(who)} returned {Py.Repr(partition.Count)} items, expected " +
            $"{expected.Count}");
        var statuses = expected.Select(r => r.TaskStatus).Distinct().Order(StringComparer.Ordinal).ToList();
        Ensure(
            statuses.Count > 1,
            $"the seed gives {Py.Repr(who)} only the status(es) {Py.Repr(statuses)}; the narrowing below needs at " +
            "least two to be discriminating");

        var narrowedTotal = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var status in statuses)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = "AssignedTo_TaskStatus",
                KeyConditionExpression = "AssignedTo = :who AND TaskStatus = :st",
                ExpressionAttributeValues = Item((":who", S(who)), (":st", S(status))),
            });
            var want = expected.Where(r => r.TaskStatus == status).ToList();
            Ensure(
                page.Count == want.Count,
                $"narrowing {Py.Repr(who)} to status {Py.Repr(status)} returned {Py.Repr(page.Count)} items, expected " +
                $"{want.Count} -- an emulator ignoring the sort key returns the whole partition " +
                $"({expected.Count})");
            Ensure(
                page.Count < partition.Count,
                $"narrowing to {Py.Repr(status)} returned {Py.Repr(page.Count)} items, which is not fewer than the " +
                $"partition's {Py.Repr(partition.Count)}");
            foreach (var item in page.Items)
            {
                Ensure(
                    item["TaskStatus"].S == status,
                    $"the narrowed query returned {Py.Repr(item["ContentId"].S)} with status " +
                    $"{Py.Repr(item["TaskStatus"].S)}, not {Py.Repr(status)}");
                seen.Add(item["ContentId"].S);
            }

            narrowedTotal += page.Count ?? 0;
        }

        Ensure(
            narrowedTotal == expected.Count,
            $"the per-status subsets total {narrowedTotal} items against a partition of " +
            $"{expected.Count}; they must partition it exactly");
        Ensure(
            seen.SetEquals(expected.Select(r => r.ContentId)),
            $"the subsets covered {Py.Repr(seen.Order(StringComparer.Ordinal))}, expected {Py.Repr(expected.Select(r => r.ContentId).Order(StringComparer.Ordinal))}");
    }
}
