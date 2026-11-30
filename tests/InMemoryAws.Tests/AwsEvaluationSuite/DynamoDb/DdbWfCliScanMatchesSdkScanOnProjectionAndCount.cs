// Translated from behavioral/dynamodb/check_ddb_wf_cli_scan_matches_sdk_scan_on_projection_and_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-cli-scan-matches-sdk-scan-on-projection-and-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfCliScanMatchesSdkScanOnProjectionAndCount
{
    private const string Check = "ddb-wf-cli-scan-matches-sdk-scan-on-projection-and-count";

    /// <summary>
    /// <c>aws dynamodb scan</c> with a projection and <c>--consistent-read</c> reaches the same Count,
    /// ScannedCount and items as the SDK's <c>Scan</c> on the same table, honouring the projection
    /// (withholding <c>timestamp</c>) through the CLI's own request and response handling too.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-cli-scan-matches-sdk-scan-on-projection-and-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "sim2real-ddbwf-cli-");

        void Projection(ScanRequest r)
        {
            r.ProjectionExpression = "id,workflowId,#s";
            r.ExpressionAttributeNames = Names(("#s", "status"));
        }

        // `aws dynamodb scan --table-name <t> --region <r> --projection-expression id,workflowId,#s
        // --expression-attribute-names {"#s":"status"} --consistent-read --output json` is this Scan,
        // paged to the end as the CLI pages, its Count and ScannedCount merged across the pages.
        // --consistent-read on BOTH routes: an eventually consistent read taken straight after
        // the seeding can legitimately come back short, and the claim here is that the two
        // CLIENTS agree, not that DynamoDB has converged.
        var cli = await ScanAll(ddb, name, Projection);
        var sdkRequest = new ScanRequest { TableName = name, ConsistentRead = true };
        Projection(sdkRequest);
        var sdk = await ddb.ScanAsync(sdkRequest);

        Ensure(
            cli.Count == sdk.Count && sdk.Count == Rows.Count,
            $"the CLI reported Count {cli.Count} and the SDK {sdk.Count}; both must be " +
            $"{Rows.Count}");
        Ensure(
            cli.Scanned == sdk.ScannedCount && sdk.ScannedCount == Rows.Count,
            $"the CLI reported ScannedCount {cli.Scanned} and the SDK " +
            $"{sdk.ScannedCount}; both must be {Rows.Count}");
        static string Normalise(IEnumerable<Dictionary<string, AttributeValue>> items) =>
            "[" + string.Join(", ", items
                .Select(i => (Id: i["id"].S, Workflow: i["workflowId"].S, Status: i["status"].S))
                .OrderBy(t => t.Id, StringComparer.Ordinal)
                .Select(t => $"({Py.Repr(t.Id)}, {Py.Repr(t.Workflow)}, {Py.Repr(t.Status)})")) + "]";
        Ensure(
            Normalise(cli.Items) == Normalise(sdk.Items),
            $"the CLI read {Normalise(cli.Items)} and the SDK {Normalise(sdk.Items)} from " +
            "the same table through the same projection");
        var want = "[" + string.Join(", ", Rows
            .Select(r => (r.Id, r.WorkflowId, r.Status))
            .OrderBy(t => t.Id, StringComparer.Ordinal)
            .Select(t => $"({Py.Repr(t.Id)}, {Py.Repr(t.WorkflowId)}, {Py.Repr(t.Status)})")) + "]";
        Ensure(Normalise(cli.Items) == want, $"the CLI route read {Normalise(cli.Items)}, expected {want}");
        Ensure(
            AllShaped(cli.Items, Rows.Count, "id", "status", "workflowId"),
            $"the CLI route returned attributes {ShapesRepr(cli.Items)}; the projection must be honoured through " +
            "the CLI too, withholding `timestamp`");
    }
}
