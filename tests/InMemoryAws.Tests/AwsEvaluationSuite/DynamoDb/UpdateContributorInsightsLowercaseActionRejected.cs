// Translated from behavioral/dynamodb/check_update_contributor_insights_lowercase_action_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-contributor-insights-lowercase-action-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateContributorInsightsLowercaseActionRejected
{
    private const string Check = "update-contributor-insights-lowercase-action-rejected";

    /// <summary>Poll DescribeContributorInsights until the table's status is <paramref name="want"/>.</summary>
    private static async Task StatusBecomes(IAmazonDynamoDB ddb, string table, string want, double budgetSeconds = 240)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        string? seen = null;
        while (FidelityTime.UtcNow < deadline)
        {
            seen = (await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table })).ContributorInsightsStatus?.Value;
            if (seen == want)
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }

        throw Fail($"contributor insights stayed {Py.Repr(seen)}, never reached {Py.Repr(want)}");
    }

    /// <summary>
    /// UpdateContributorInsights refuses the lowercase action 'enable' (the enum is
    /// case-sensitive) and the table stays DISABLED; the action 'ENABLE' then turns it on.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-contributor-insights-lowercase-action-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ciaction-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        // Sent as JSON: the .NET SDK would send "enable" as its constant ENABLE.
        var got = await ctx.RawRefusal("UpdateContributorInsights", new Dictionary<string, string>
        {
            ["TableName"] = table,
            ["ContributorInsightsAction"] = "enable",
        }, answer => $"UpdateContributorInsights was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'enable' at 'contributorInsightsAction' failed to "
            + "satisfy constraint: Member must satisfy enum value set: [ENABLE, DISABLE]"),
            $"the lowercase action answered {Py.Repr(got)}");

        var before = (await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table })).ContributorInsightsStatus?.Value;
        Ensure(before == "DISABLED", $"after the refused update the status reads {Py.Repr(before)}");

        var accepted = await ddb.UpdateContributorInsightsAsync(new UpdateContributorInsightsRequest
        {
            TableName = table,
            ContributorInsightsAction = ContributorInsightsAction.ENABLE,
        });
        Ensure(accepted.TableName == table, $"ENABLE answered for table {Py.Repr(accepted.TableName)}");
        await StatusBecomes(ddb, table, "ENABLED");
    }
}
