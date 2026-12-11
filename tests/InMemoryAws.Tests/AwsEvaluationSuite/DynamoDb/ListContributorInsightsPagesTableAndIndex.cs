// Translated from behavioral/dynamodb/check_list_contributor_insights_pages_table_and_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.list-contributor-insights-pages-table-and-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListContributorInsightsPagesTableAndIndex
{
    private const string Check = "list-contributor-insights-pages-table-and-index";
    private const string Index = "by-region";

    /// <summary>
    /// With insights on a table and its index, a one-entry page of the table's listing returns a
    /// token whose next page holds the other entry and no token, and an unissued token is refused.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ListContributorInsights.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.list-contributor-insights-pages-table-and-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-cipage-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("region", ScalarAttributeType.S)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var before = await ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table, MaxResults = 1 });
        Ensure(
            (before.ContributorInsightsSummaries ?? []).Count == 0 && before.NextToken is null,
            $"with insights never enabled the table's listing was {Repr(before)}");

        foreach (var index in new[] { null, Index })
        {
            await ddb.UpdateContributorInsightsAsync(new UpdateContributorInsightsRequest
            {
                TableName = table,
                IndexName = index,
                ContributorInsightsAction = ContributorInsightsAction.ENABLE,
            });
        }

        var deadline = Math.Max(30.0, ctx.TimeLeftSeconds - 90.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var states = (await Insights(ddb, table, null), await Insights(ddb, table, Index));
            if (states == ("ENABLED", "ENABLED"))
            {
                break;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"contributor insights never reached ENABLED: {Py.Repr(states)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        var first = await ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table, MaxResults = 1 });
        var page1 = first.ContributorInsightsSummaries ?? [];
        Ensure(page1.Count == 1, $"a page of size 1 held {page1.Count} entries: {Repr(page1)}");
        var token = first.NextToken;
        Ensure(!string.IsNullOrEmpty(token), $"a full first page carried no NextToken: {Repr(first)}");

        var second = await ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table, MaxResults = 1, NextToken = token });
        var page2 = second.ContributorInsightsSummaries ?? [];
        Ensure(page2.Count == 1, $"the continuation page held {page2.Count} entries: {Repr(page2)}");
        Ensure(second.NextToken is null, $"the last page still carried a token: {Repr(second)}");

        var seen = page1.Concat(page2).Select(s => ((string)s.TableName, (string?)s.IndexName, (string?)s.ContributorInsightsStatus?.Value)).ToList();
        var want = new HashSet<(string, string?, string?)> { (table, null, "ENABLED"), (table, Index, "ENABLED") };
        Ensure(
            seen.Distinct().Count() == seen.Count && want.SetEquals(seen),
            $"the two pages listed {Py.Repr(seen)}, expected the table and its index once each");

        var whole = await ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest { TableName = table });
        var unpaged = (whole.ContributorInsightsSummaries ?? []).Select(s => ((string)s.TableName, (string?)s.IndexName)).ToHashSet();
        Ensure(
            unpaged.SetEquals([(table, null), (table, Index)]) && whole.NextToken is null,
            $"an unpaged listing returned {Repr(whole)}");

        var error = await FidelityContext.CaptureError(() => ddb.ListContributorInsightsAsync(new ListContributorInsightsRequest
        {
            TableName = table,
            MaxResults = 1,
            NextToken = "never-issued",
        })) ?? throw Fail("the call was expected to be refused but returned a response");
        var got = (error.Code, error.Message);
        Ensure(got == ("ValidationException", "The provided next token is invalid"), $"a token the service never issued gave {Py.Repr(got)}");
    }

    private static string Repr(IEnumerable<ContributorInsightsSummary> summaries) =>
        Py.Repr(summaries.Select(s => (s.TableName, s.IndexName, s.ContributorInsightsStatus?.Value)).ToList());

    private static string Repr(ListContributorInsightsResponse response) =>
        $"{{'ContributorInsightsSummaries': {Repr(response.ContributorInsightsSummaries ?? [])}, 'NextToken': {Py.Repr(response.NextToken)}}}";

    private static async Task<string?> Insights(IAmazonDynamoDB ddb, string table, string? index) =>
        (await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = index }))
            .ContributorInsightsStatus?.Value;

    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 120);
    }
}
