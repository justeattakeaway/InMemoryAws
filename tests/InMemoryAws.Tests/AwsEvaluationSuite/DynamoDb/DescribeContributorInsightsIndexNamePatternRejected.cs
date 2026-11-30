// Translated from behavioral/dynamodb/check_describe_contributor_insights_index_name_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-contributor-insights-index-name-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeContributorInsightsIndexNamePatternRejected
{
    private const string Check = "describe-contributor-insights-index-name-pattern-rejected";

    // From a field: the SDK's analyzers refuse a literal outside the modelled pattern.
    private static readonly string SpacedName = "by owner";

    /// <summary>
    /// DescribeContributorInsights refuses an IndexName with a character outside [a-zA-Z0-9_.-],
    /// and answers for the same table's real GSI, whose name uses each permitted punctuation mark.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-contributor-insights-index-name-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-ciidx-");
        var index = "by_owner.v-1";
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            BillingMode = BillingMode.PAY_PER_REQUEST,
            AttributeDefinitions = [new("docId", ScalarAttributeType.S), new("owner", ScalarAttributeType.S)],
            KeySchema = [new("docId", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = index,
                    KeySchema = [new("owner", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var control = await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = index });
        var seen = (control.TableName, control.IndexName, control.ContributorInsightsStatus?.Value);
        Ensure(seen == (table, index, "DISABLED"), $"DescribeContributorInsights for the table's GSI answered {Py.Repr(seen)}");

        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = SpacedName }),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'by owner' at 'indexName' failed to satisfy "
            + "constraint: Member must satisfy regular expression pattern: [a-zA-Z0-9_.-]+"),
            $"an IndexName containing a space answered {Py.Repr(got)}");

        // The refusal is about the name's characters: the table and its index are unaffected.
        var again = await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = index });
        Ensure(again.ContributorInsightsStatus?.Value == "DISABLED",
            $"after the refusal the GSI reports {Py.Repr(again.ContributorInsightsStatus)}");
        var names = (await ddb.DescribeTableAsync(table)).Table.GlobalSecondaryIndexes.Select(g => g.IndexName).ToList();
        Ensure(names.SequenceEqual([index]), $"the table's GSIs are now {Py.Repr(names)}");
    }
}
