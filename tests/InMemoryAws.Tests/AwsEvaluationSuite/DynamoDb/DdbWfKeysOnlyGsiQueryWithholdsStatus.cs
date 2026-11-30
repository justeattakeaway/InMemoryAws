// Translated from behavioral/dynamodb/check_ddb_wf_keys_only_gsi_query_withholds_status.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-keys-only-gsi-query-withholds-status</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfKeysOnlyGsiQueryWithholdsStatus
{
    private const string Check = "ddb-wf-keys-only-gsi-query-withholds-status";

    /// <summary>
    /// A KEYS_ONLY index returns only the key attributes and withholds <c>status</c>, while an ALL
    /// index on the same items returns it; a ProjectionExpression that names <c>status</c> explicitly is
    /// refused against the KEYS_ONLY index and accepted against the ALL one.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-keys-only-gsi-query-withholds-status")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(
            ctx, Check, "sim2real-ddbwf-ko-", null,
            WorkflowIndex(ProjectionType.ALL), WorkflowIndex(ProjectionType.KEYS_ONLY, "WorkflowKeysOnly"));
        await PollIndex(ddb, name, "WorkflowKeysOnly", Rows.Count);
        await PollIndex(ddb, name, WfIndex, Rows.Count);

        QueryRequest Alpha(string index, bool projectStatus = false) => new()
        {
            TableName = name,
            IndexName = index,
            KeyConditionExpression = "workflowId = :w",
            ExpressionAttributeValues = Item((":w", S("wf-alpha"))),
            ProjectionExpression = projectStatus ? "#s" : null,
            ExpressionAttributeNames = projectStatus ? Names(("#s", "status")) : null,
        };

        var keysOnly = await ddb.QueryAsync(Alpha("WorkflowKeysOnly"));
        var alpha = Rows.Count(r => r.WorkflowId == "wf-alpha");
        Ensure(keysOnly.Count == alpha, $"the KEYS_ONLY index query returned Count {keysOnly.Count}, expected {alpha}");
        Ensure(
            keysOnly.ScannedCount == alpha,
            $"ScannedCount is {keysOnly.ScannedCount}; a key-condition query examines only the " +
            $"matching partition, so it must equal {alpha}");
        Ensure(
            AllShaped(keysOnly.Items, alpha, "id", "timestamp", "workflowId"),
            $"KEYS_ONLY items carry {ShapesRepr(keysOnly.Items)}; the projection must yield exactly the index key plus " +
            "the table's own two key attributes, and must WITHHOLD `status`");

        // The differential control: the ALL index over the same items DOES carry `status`.
        var projectedAll = await ddb.QueryAsync(Alpha(WfIndex));
        Ensure(
            AllShaped(projectedAll.Items, alpha, "id", "status", "timestamp", "workflowId"),
            $"the ProjectionType=ALL index returned {ShapesRepr(projectedAll.Items)}; it must carry every attribute " +
            "including `status`, which is what makes the KEYS_ONLY absence above a real projection");

        // Naming `status` by ProjectionExpression against the KEYS_ONLY index is refused outright,
        // not silently served; the identical expression against the ALL index on the same table and
        // the same partition is the positive control, so the refusal is tied to this one index.
        var error = await FidelityContext.CaptureError(() => ddb.QueryAsync(Alpha("WorkflowKeysOnly", projectStatus: true)));
        Ensure(
            error?.Code == "ValidationException",
            "a ProjectionExpression naming `status` against the KEYS_ONLY index WorkflowKeysOnly " +
            $"must be refused with ValidationException, got {error?.Code ?? "None"}: {Py.Repr(error?.Message)}");
        Ensure(
            error!.Message ==
            "One or more parameter values were invalid: Global secondary index WorkflowKeysOnly " +
            "does not project [status]",
            $"expected AWS's exact ValidationException message, got {Py.Repr(error.Message)}");

        var control = await ddb.QueryAsync(Alpha(WfIndex, projectStatus: true));
        List<string> statuses = [.. control.Items.Select(i => i["status"].S).Order(StringComparer.Ordinal)];
        Ensure(
            statuses.SequenceEqual(Enumerable.Repeat("completed", alpha)),
            "the identical ProjectionExpression against the ALL index WorkflowIndex must be accepted " +
            $"and return `status`, got {Py.Repr(control.Items)}");
    }
}
