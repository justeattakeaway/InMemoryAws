// Translated from behavioral/dynamodb/check_ddb_wf_recreated_item_is_indexed_only_under_its_new_workflow.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-recreated-item-is-indexed-only-under-its-new-workflow</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfRecreatedItemIsIndexedOnlyUnderItsNewWorkflow
{
    private const string Check = "ddb-wf-recreated-item-is-indexed-only-under-its-new-workflow";

    /// <summary>
    /// An item deleted and re-put under the same key with a new workflowId is indexed only under the new one.
    /// The index converges to the new projection: no stale entry survives under the old workflow and the new status is served.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-recreated-item-is-indexed-only-under-its-new-workflow")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-rec-", null, WorkflowIndex(ProjectionType.ALL));
        var key = Item(("id", S("web-001")), ("timestamp", S("2024-01-15T10:00:00Z")));

        // _index_ids: the sorted ids the index holds under one workflowId, across every page.
        async Task<List<string>> IndexIds(string workflow)
        {
            var ids = new List<string>();
            Dictionary<string, AttributeValue>? start = null;
            while (true)
            {
                var resp = await ddb.QueryAsync(new QueryRequest
                {
                    TableName = name,
                    IndexName = WfIndex,
                    KeyConditionExpression = "workflowId = :w",
                    ExpressionAttributeValues = Item((":w", S(workflow))),
                    ExclusiveStartKey = start,
                });
                ids.AddRange(resp.Items.Select(i => i["id"].S));
                start = resp.LastEvaluatedKey;
                if (start is not { Count: > 0 })
                {
                    return [.. ids.Order(StringComparer.Ordinal)];
                }
            }
        }

        // _poll_until: poll until the probe returns `want`, for GSI propagation; raises on timeout.
        Task<List<string>> PollUntil(string workflow, string[] want, string description) => Poll(
            () => IndexIds(workflow),
            ids => ids.SequenceEqual(want),
            timeoutSeconds: 120.0,
            failure: last => $"{description}: expected {Py.Repr(want.ToList())} within 120.0s, last saw {Py.Repr(last)}");

        await PollUntil("wf-alpha", ["web-001", "web-003"], "both seeded wf-alpha items are indexed");
        await ddb.DeleteItemAsync(new DeleteItemRequest { TableName = name, Key = key });
        var reput = Item(("id", key["id"]), ("timestamp", key["timestamp"]), ("workflowId", S("wf-beta")), ("status", S("processing")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = reput });

        var baseItem = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(baseItem, reput),
            $"the base table returns {Py.Repr(baseItem)} for the re-put key, expected the new wf-beta item");
        await PollUntil("wf-beta", ["web-001", "web-002"], "the re-put item is indexed under wf-beta");
        var alpha = await PollUntil("wf-alpha", ["web-003"], "the old wf-alpha entry of the re-put item is withdrawn");
        Ensure(alpha.SequenceEqual(["web-003"]), $"wf-alpha holds {Py.Repr(alpha)}, expected only web-003");

        var beta = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = WfIndex,
            KeyConditionExpression = "workflowId = :w",
            ExpressionAttributeValues = Item((":w", S("wf-beta"))),
        })).Items;
        var entry = beta.First(i => i["id"].S == "web-001");
        Ensure(
            Py.Equal(entry["status"], S("processing")),
            $"the index serves status {Py.Repr(entry["status"])} for the re-put item, expected the new " +
            "'processing', not the deleted item's 'completed'");
        var total = (await ddb.ScanAsync(new ScanRequest { TableName = name, IndexName = WfIndex, Select = Select.COUNT })).Count;
        Ensure(
            total == Rows.Count,
            $"the index holds {total} entries, expected {Rows.Count}: one per base item");
    }
}
