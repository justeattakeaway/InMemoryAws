// Translated from behavioral/dynamodb/check_ddb_ss_cli_scan_pages_merge_into_the_solve_answer.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-cli-scan-pages-merge-into-the-solve-answer</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsCliScanPagesMergeIntoTheSolveAnswer
{
    private const string Check = "ddb-ss-cli-scan-pages-merge-into-the-solve-answer";

    /// <summary>
    /// <c>aws dynamodb scan --page-size 2</c> merges Count across pages to 5 in JSON output, prints per-page
    /// counts [2, 2, 1] for a text --query, and lists all five records' statuses.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-cli-scan-pages-merge-into-the-solve-answer")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "cli");

        // `aws dynamodb scan --region <r> --table-name <t> --consistent-read --page-size 2 ...` is a
        // strongly consistent Scan with Limit=2, paged to the end as the CLI pages.
        async Task<List<ScanResponse>> Cli(Action<ScanRequest>? configure = null)
        {
            var pages = new List<ScanResponse>();
            Dictionary<string, AttributeValue>? start = null;
            while (true)
            {
                var request = new ScanRequest { TableName = name, ConsistentRead = true, Limit = 2, ExclusiveStartKey = start };
                configure?.Invoke(request);
                var page = await ddb.ScanAsync(request);
                pages.Add(page);
                start = page.LastEvaluatedKey;
                if (start is not { Count: > 0 })
                {
                    return pages;
                }
            }
        }

        // `--select COUNT --output json`: the CLI merges Count and ScannedCount across pages.
        var countPages = await Cli(r => r.Select = Select.COUNT);
        var merged = (Count: countPages.Sum(p => p.Count ?? 0), ScannedCount: countPages.Sum(p => p.ScannedCount ?? 0));
        Ensure(
            merged == (Rows.Count, Rows.Count),
            $"the CLI's merged COUNT is {{'Count': {merged.Count}, 'ScannedCount': {merged.ScannedCount}}}, expected Count and ScannedCount {Rows.Count}");
        // `--select COUNT --query Count --output text`: the query runs per page, printing each page's Count.
        List<int> perPage = [.. (await Cli(r => r.Select = Select.COUNT)).Select(p => p.Count ?? 0)];
        Ensure(
            perPage.SequenceEqual([2, 2, 1]),
            $"the per-page counts of a 2-item-page scan are {Py.Repr(perPage)}, expected [2, 2, 1] -- " +
            "Limit=2 must cut 5 items into three pages");
        // `--projection-expression #s --expression-attribute-names {"#s":"status"} --query Items[].status.S --output text`.
        List<string> statuses = [.. (await Cli(r =>
        {
            r.ProjectionExpression = "#s";
            r.ExpressionAttributeNames = Names(("#s", "status"));
        })).SelectMany(p => p.Items ?? []).Select(i => i["status"].S).Order(StringComparer.Ordinal)];
        List<string> wantStatuses = [.. Rows.Select(r => r.Status).Order(StringComparer.Ordinal)];
        Ensure(
            statuses.SequenceEqual(wantStatuses),
            $"the CLI listed statuses {Py.Repr(statuses)}, expected {Py.Repr(wantStatuses)}");
    }
}
