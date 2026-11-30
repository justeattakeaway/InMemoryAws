// Translated from behavioral/dynamodb/check_describe_contributor_insights_index_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-contributor-insights-index-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeContributorInsightsIndexNameLengthBoundsRejected
{
    private const string Check = "describe-contributor-insights-index-name-length-bounds-rejected";

    private static GlobalSecondaryIndex Gsi(string name) => new()
    {
        IndexName = name,
        KeySchema = [new("alt", KeyType.HASH)],
        Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
    };

    /// <summary>
    /// DescribeContributorInsights answers for indexes named with exactly 3 and 255 characters
    /// and refuses an index name of 2 or 256 characters with a length validation error.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-contributor-insights-index-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // Client-side validation would stop the short name before it reaches the service.
        var raw = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ciname-");
        var shortest = "ix3";
        var longest = new string('x', 255);

        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S), new("alt", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            GlobalSecondaryIndexes = [Gsi(shortest), Gsi(longest)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        foreach (var name in new[] { shortest, longest })
        {
            var described = await ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = name });
            Ensure((described.TableName, described.IndexName, described.ContributorInsightsStatus?.Value) == (table, name, "DISABLED"),
                $"index of {name.Length} characters described as {Py.Repr((described.TableName, described.IndexName, described.ContributorInsightsStatus))}");
        }

        (string?, string?) refusal = (
            "ValidationException",
            "IndexName must be at least 3 characters long and at most 255 characters long");
        var tooLong = new string('x', 256);
        var got = await DynamoDbTableChecks.RefusalOf(
            () => ddb.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = tooLong }),
            answer => $"no refusal came back; the answer was {answer}");
        Ensure(got == refusal, $"a 256-character index name was answered with {Py.Repr(got)}");

        var tooShort = "ix";
        got = await DynamoDbTableChecks.RefusalOf(
            () => raw.DescribeContributorInsightsAsync(new DescribeContributorInsightsRequest { TableName = table, IndexName = tooShort }),
            answer => $"no refusal came back; the answer was {answer}");
        Ensure(got == refusal, $"a 2-character index name was answered with {Py.Repr(got)}");
    }
}
