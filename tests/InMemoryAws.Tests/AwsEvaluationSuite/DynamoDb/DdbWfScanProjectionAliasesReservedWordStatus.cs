// Translated from behavioral/dynamodb/check_ddb_wf_scan_projection_aliases_reserved_word_status.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-scan-projection-aliases-reserved-word-status</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfScanProjectionAliasesReservedWordStatus
{
    private const string Check = "ddb-wf-scan-projection-aliases-reserved-word-status";

    /// <summary>
    /// A ProjectionExpression aliasing reserved word <c>status</c> returns exactly the named attributes.
    /// The unnamed sort key <c>timestamp</c> is withheld and <c>#s</c> resolves via ExpressionAttributeNames.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-scan-projection-aliases-reserved-word-status")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-proj-");

        var resp = await ddb.ScanAsync(new ScanRequest
        {
            TableName = name,
            ProjectionExpression = "id,workflowId,#s",
            ExpressionAttributeNames = Names(("#s", "status")),
            ConsistentRead = true,
        });
        Ensure(
            resp.Count == Rows.Count,
            $"the projected scan returned Count {resp.Count}, expected {Rows.Count} -- a " +
            "ProjectionExpression narrows ATTRIBUTES, never the item set");
        Ensure(resp.ScannedCount == Rows.Count, $"ScannedCount is {resp.ScannedCount}, expected {Rows.Count}");
        Ensure(
            AllShaped(resp.Items, Rows.Count, "id", "status", "workflowId"),
            $"the projected items carry attributes {ShapesRepr(resp.Items)}; every item must carry exactly " +
            "id+workflowId+status, and the sort key `timestamp` must be WITHHELD because the " +
            "expression does not name it");
        var got = resp.Items.ToDictionary(i => i["id"].S, i => (i["workflowId"].S, i["status"].S), StringComparer.Ordinal);
        var want = Rows.ToDictionary(r => r.Id, r => (r.WorkflowId!, r.Status), StringComparer.Ordinal);
        Ensure(
            got.Count == want.Count && got.All(kv => want.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"the projected values are {Py.Repr(got)}, expected {Py.Repr(want)} -- `#s` must resolve to the reserved " +
            "attribute `status` and carry its stored value");
    }
}
