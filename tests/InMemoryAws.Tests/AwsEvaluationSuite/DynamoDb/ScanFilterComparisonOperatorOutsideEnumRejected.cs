// Translated from behavioral/dynamodb/check_scan_filter_comparison_operator_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-filter-comparison-operator-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanFilterComparisonOperatorOutsideEnumRejected
{
    private const string Check = "scan-filter-comparison-operator-outside-enum-rejected";

    /// <summary>
    /// A legacy ScanFilter naming STARTS_WITH, which is not a ComparisonOperator, is refused,
    /// while BEGINS_WITH on the same attribute returns exactly the items with that prefix.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-filter-comparison-operator-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-scanop-");
        await ddb.CreateKeyedTable(table, "title", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 100));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        foreach (var title in new[] { "riverbank", "river", "riverside", "lakeshore", "Riverton" })
        {
            await ddb.PutItemAsync(table, Item(("title", S(title))));
        }

        var got = (await Refusal(
            () => ScanTitles(ddb, table, "STARTS_WITH"),
            answer => $"Scan was expected to be refused but was accepted: {answer}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Value 'STARTS_WITH' at 'scanFilter.title.member.comparisonOperator' failed to satisfy " +
                "constraint: Member must satisfy enum value set: [IN, NULL, BETWEEN, LT, NOT_CONTAINS, EQ, " +
                "GT, NOT_NULL, NE, LE, BEGINS_WITH, GE, CONTAINS]"),
            $"ComparisonOperator STARTS_WITH gave {Py.Repr(got)}");

        var matched = await ScanTitles(ddb, table, "BEGINS_WITH");
        Ensure(
            matched.SetEquals(["riverbank", "river", "riverside"]),
            $"BEGINS_WITH 'river' matched {Py.Repr(Sorted(matched))}, expected the three lowercase titles");
    }

    /// <summary>The check's <c>_scan_titles</c>: every title the paginated ScanFilter matches.</summary>
    private static async Task<HashSet<string>> ScanTitles(IAmazonDynamoDB ddb, string table, string op)
    {
        var pages = await SeededTable.ScanAll(ddb, table, request => request.ScanFilter = new Dictionary<string, Condition>(StringComparer.Ordinal)
        {
            ["title"] = new Condition { ComparisonOperator = new ComparisonOperator(op), AttributeValueList = [S("river")] },
        });
        return [.. pages.Items.Select(item => item["title"].S)];
    }
}
