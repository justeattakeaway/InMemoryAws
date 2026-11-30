// Translated from behavioral/dynamodb/check_list_contributor_insights_max_results_above_hundred_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-contributor-insights-max-results-above-hundred-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListContributorInsightsMaxResultsAboveHundredRejected
{
    private const string Check = "list-contributor-insights-max-results-above-hundred-rejected";

    // From a field: the SDK's analyzers refuse a literal value above the modelled maximum.
    private static readonly int OverMax = 101;

    /// <summary>The table's Contributor Insights status once it is no longer in a transitional state.</summary>
    private static async Task<string?> InsightsStatus(IAmazonDynamoDB ddb, string table, double budgetSeconds = 300)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var status = (await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table }))
                .ContributorInsightsStatus?.Value;
            if (status is "ENABLED" or "DISABLED")
            {
                return status;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"Contributor Insights stayed {Py.Repr(status)} for {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Disable Contributor Insights on <paramref name="table"/> once enabling has settled, and wait for it.</summary>
    private static Func<Task> SwitchOff(IAmazonDynamoDB ddb, string table) => async () =>
    {
        try
        {
            if (await InsightsStatus(ddb, table) == "ENABLED")
            {
                await ddb.UpdateContributorInsightsAsync(new UpdateContributorInsightsRequest
                {
                    TableName = table,
                    ContributorInsightsAction = ContributorInsightsAction.DISABLE,
                });
                await InsightsStatus(ddb, table);
            }
        }
        catch (ResourceNotFoundException)
        {
        }
    };

    /// <summary>
    /// ListContributorInsights refuses MaxResults 101 with a ValidationException, while MaxResults
    /// 100, the documented ceiling, lists the table's enabled Contributor Insights rule.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-contributor-insights-max-results-above-hundred-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-cimax-");
        await ddb.CreateKeyedTable(table, "device", Check);
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.AwaitTableActive(table);
                await ddb.DeleteTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
            }

            await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
        });
        await ddb.AwaitTableActive(table);
        await ddb.UpdateContributorInsightsAsync(new UpdateContributorInsightsRequest
        {
            TableName = table,
            ContributorInsightsAction = ContributorInsightsAction.ENABLE,
        });
        ctx.OnCleanup(SwitchOff(ddb, table));
        var status = await InsightsStatus(ddb, table);
        Ensure(status == "ENABLED", $"enabling Contributor Insights settled at {Py.Repr(status)}");

        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table, MaxResults = OverMax }),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value '101' at 'maxResults' failed to satisfy constraint: "
            + "Member must have value less than or equal to 100"),
            $"MaxResults 101 was answered with {Py.Repr(got)}");

        var listed = await ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table, MaxResults = 100 });
        var rows = (listed.ContributorInsightsSummaries ?? [])
            .Select(s => ((string?)s.TableName, (string?)s.IndexName, s.ContributorInsightsStatus?.Value)).ToList();
        Ensure(rows.SequenceEqual([((string?)table, (string?)null, (string?)"ENABLED")]),
            $"MaxResults 100 listed {rows.Count} summaries for the table: {Py.Repr(rows)}");
    }
}
