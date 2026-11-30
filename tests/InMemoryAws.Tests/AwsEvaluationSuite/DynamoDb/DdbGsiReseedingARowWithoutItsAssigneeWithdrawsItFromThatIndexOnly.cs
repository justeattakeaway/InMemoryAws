// Translated from behavioral/dynamodb/check_ddb_gsi_reseeding_a_row_without_its_assignee_withdraws_it_from_that_index_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-reseeding-a-row-without-its-assignee-withdraws-it-from-that-index-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiReseedingARowWithoutItsAssigneeWithdrawsItFromThatIndexOnly
{
    private const string Check = "ddb-gsi-reseeding-a-row-without-its-assignee-withdraws-it-from-that-index-only";

    private const string SparseIndex = "AssignedTo_TaskStatus";

    /// <summary>
    /// Re-seeding one row without AssignedTo withdraws it from the AssignedTo_TaskStatus index only; the other five indexes keep serving it, and restoring the row re-indexes it.
    /// An overwrite that drops an index key must remove the stale index entry, not leave it serving the old assignee.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/bp-indexes-general-sparse-indexes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-reseeding-a-row-without-its-assignee-withdraws-it-from-that-index-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-sparse-");
        await Seed(ctx, name);
        foreach (var index in Indexes)
        {
            await PollUntil(() => Count(ddb, name, index.Name), n => n == Records.Count,
                $"index {Py.Repr(index.Name)} counts all {Records.Count} seeded items");
        }

        var row = Records[11];
        var (who, status) = (row.AssignedTo, row.TaskStatus);
        var unassigned = ItemOf(row);
        unassigned.Remove("AssignedTo");
        var edited = Records.Select(ItemOf).ToList();
        edited[11] = unassigned;
        await SeedInBatches(ddb, name, edited, what: "");

        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = KeyOf(row), ConsistentRead = true })).Item;
        Ensure(Py.Equal(stored, unassigned), $"the re-seeded row reads {Py.Repr(stored)}, expected {Py.Repr(unassigned)}");

        var peers = Records.Where(r => r.AssignedTo == who && r.ContentId != row.ContentId).Select(r => r.ContentId).ToHashSet(StringComparer.Ordinal);
        await PollUntil(() => Assignee(ddb, name, who), got => got.SetEquals(peers),
            $"the {SparseIndex} index lists {Py.Repr(peers.Order(StringComparer.Ordinal))} for {who}");
        await PollUntil(() => Count(ddb, name, SparseIndex), n => n == Records.Count - 1,
            $"index {Py.Repr(SparseIndex)} counts {Records.Count - 1} items");
        foreach (var index in Indexes.Where(i => i.Name != SparseIndex))
        {
            await PollUntil(() => Count(ddb, name, index.Name), n => n == Records.Count,
                $"index {Py.Repr(index.Name)} still counts {Records.Count} after the overwrite: only the index " +
                "keyed on the dropped attribute loses the item");
        }

        var viaStatus = await PollUntil(
            async () => (await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                IndexName = "TaskStatus_CreationTime",
                KeyConditionExpression = "TaskStatus = :s AND CreationTime = :c",
                ExpressionAttributeValues = Item((":s", S(status)), (":c", N(row.CreationTime.ToString(CultureInfo.InvariantCulture)))),
            })).Items,
            items => items.Count == 1 && Py.Equal(items[0], unassigned),
            "the TaskStatus_CreationTime index serves the overwritten row without AssignedTo");
        Ensure(viaStatus.Count == 1 && Py.Equal(viaStatus[0], unassigned), $"the status index serves {Py.Repr(viaStatus)}");

        await Seed(ctx, name);
        await PollUntil(() => Assignee(ddb, name, who), got => got.SetEquals(peers.Append(row.ContentId)),
            $"the {SparseIndex} index lists {row.ContentId} again once the row is restored");
    }

    private static async Task<HashSet<string>> Assignee(IAmazonDynamoDB ddb, string table, string who)
    {
        var items = new List<Dictionary<string, AttributeValue>>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = SparseIndex,
                KeyConditionExpression = "AssignedTo = :w",
                ExpressionAttributeValues = Item((":w", S(who))),
                ExclusiveStartKey = start,
            });
            items.AddRange(page.Items ?? []);
            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                return items.Select(i => i["ContentId"].S).ToHashSet(StringComparer.Ordinal);
            }
        }
    }

    /// <summary>GSIs are maintained asynchronously: poll until the predicate holds, raise at the deadline.</summary>
    private static Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, string description, double timeoutS = 180.0) =>
        Poll(probe, predicate, timeoutS, failure: last => $"{description}: not reached within {Py.Repr(timeoutS)}s, last {Py.Repr(last)}");
}
