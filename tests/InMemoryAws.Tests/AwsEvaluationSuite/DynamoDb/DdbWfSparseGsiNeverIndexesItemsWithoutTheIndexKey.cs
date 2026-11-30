// Translated from behavioral/dynamodb/check_ddb_wf_sparse_gsi_never_indexes_items_without_the_index_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-sparse-gsi-never-indexes-items-without-the-index-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfSparseGsiNeverIndexesItemsWithoutTheIndexKey
{
    private const string Check = "ddb-wf-sparse-gsi-never-indexes-items-without-the-index-key";

    private const int AbsenceRounds = 5;

    /// <summary>
    /// An item lacking the GSI partition-key attribute never reaches the index, while siblings do.
    /// Seeded and later items arriving first make the absence evidence rather than a race.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-sparse-gsi-never-indexes-items-without-the-index-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-sprs-", null, WorkflowIndex(ProjectionType.ALL));

        async Task<HashSet<string>> IndexIds() =>
            [.. (await ScanAll(ddb, name, r =>
            {
                r.IndexName = WfIndex;
                r.ConsistentRead = null;
            })).Items.Select(i => i["id"].S)];

        // _poll_index: the index's size, polled until it reaches `want`; the last size at the deadline.
        async Task<int> PollIndexSize(int want) => await Poll(async () => (await IndexIds()).Count, n => n == want, timeoutSeconds: 120.0);

        string SortedRepr(IEnumerable<string> ids) => Py.Repr(ids.Order(StringComparer.Ordinal).ToList());

        // Positive control FIRST: prove the index is live and draining before opening the window.
        var indexed = await PollIndexSize(Rows.Count);
        Ensure(
            indexed == Rows.Count,
            $"the index held {indexed} of {Rows.Count} seeded items; without a proven-live index an " +
            "absence below would grade nothing");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = Item(("id", S("web-004")), ("timestamp", S("2024-01-16T00:00:00Z")), ("status", S("queued"))),
        });
        var baseCount = await Count(ddb, name);
        Ensure(
            baseCount == Rows.Count + 1,
            $"the base table holds {baseCount} items after the unindexed write, expected " +
            $"{Rows.Count + 1} -- the item must exist in the table it was written to");

        // A second INDEXED write, so the index is observed to keep draining during the window.
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = Item(("id", S("web-005")), ("timestamp", S("2024-01-16T01:00:00Z")), ("workflowId", S("wf-gamma")), ("status", S("queued"))),
        });
        var arrived = await PollIndexSize(Rows.Count + 1);
        Ensure(
            arrived == Rows.Count + 1,
            $"the LATER indexed write never reached the index ({arrived} items); the index stopped " +
            "draining, so nothing below is evidence");

        var expectedIds = Rows.Select(r => r.Id).Append("web-005").ToHashSet(StringComparer.Ordinal);
        for (var round = 0; round < AbsenceRounds; round++)
        {
            var ids = await IndexIds();
            Ensure(
                !ids.Contains("web-004"),
                $"round {round}: the unindexed item 'web-004' appeared in the index alongside " +
                $"{SortedRepr(ids)} -- an item missing the index partition key must never be indexed");
            Ensure(
                ids.SetEquals(expectedIds),
                $"round {round}: the index holds {SortedRepr(ids)}, expected exactly the items that " +
                "carry a workflowId");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }

        // And the repair closes the loop: giving the item a workflowId DOES index it.
        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = Item(("id", S("web-004")), ("timestamp", S("2024-01-16T00:00:00Z")), ("workflowId", S("wf-delta")), ("status", S("queued"))),
        });
        var repaired = await PollIndexSize(Rows.Count + 2);
        Ensure(
            repaired == Rows.Count + 2,
            $"after adding workflowId the index holds {repaired} items, expected " +
            $"{Rows.Count + 2} -- without this the absence above could be a broken index rather than " +
            "a sparse one");
        var finalIds = await IndexIds();
        Ensure(
            finalIds.Contains("web-004"),
            "'web-004' is still absent from the index after acquiring a workflowId: the index holds " +
            $"{SortedRepr(finalIds)}");
    }
}
