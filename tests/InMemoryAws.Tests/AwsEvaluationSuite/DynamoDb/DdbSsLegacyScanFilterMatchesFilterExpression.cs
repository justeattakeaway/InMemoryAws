// Translated from behavioral/dynamodb/check_ddb_ss_legacy_scan_filter_matches_filter_expression.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-legacy-scan-filter-matches-filter-expression</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsLegacyScanFilterMatchesFilterExpression
{
    private const string Check = "ddb-ss-legacy-scan-filter-matches-filter-expression";

    /// <summary>
    /// The legacy ScanFilter IN + AttributesToGet returns the same records and attributes as FilterExpression IN + projection.
    /// Both routes must select the same two records and return the same two attributes; an
    /// emulator that ignores ScanFilter returns all five.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-legacy-scan-filter-matches-filter-expression")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "lgcy");
        string[] wanted = ["inactive", "suspended"];
        var legacy = await ScanAll(ddb, name, r =>
        {
            r.AttributesToGet = ["id", "status"];
            r.ScanFilter = new Dictionary<string, Condition>(StringComparer.Ordinal)
            {
                ["status"] = new Condition
                {
                    AttributeValueList = [.. wanted.Select(S)],
                    ComparisonOperator = ComparisonOperator.IN,
                },
            };
        });
        var modern = await ScanAll(ddb, name, r =>
        {
            r.ProjectionExpression = "id, #s";
            r.FilterExpression = "#s IN (:a, :b)";
            r.ExpressionAttributeNames = Names(("#s", "status"));
            r.ExpressionAttributeValues = Item((":a", S(wanted[0])), (":b", S(wanted[1])));
        });
        var expected = IdsWhere(r => wanted.Contains(r.Status));
        Ensure(Ids(legacy.Items).SequenceEqual(expected), $"ScanFilter IN returned {ListRepr(Ids(legacy.Items))}, expected {ListRepr(expected)}");
        Ensure(
            (legacy.Count, legacy.Scanned) == (modern.Count, modern.Scanned) && (modern.Count, modern.Scanned) == (expected.Count, Rows.Count),
            $"legacy Count/Scanned ({legacy.Count}, {legacy.Scanned}) vs expression ({modern.Count}, {modern.Scanned}), expected " +
            $"({expected.Count}, {Rows.Count}) for both");
        static string Norm(IEnumerable<Dictionary<string, AttributeValue>> items) =>
            "[" + string.Join(", ", items
                .Select(i => (Id: i["id"].S, Keys: TupleRepr(i.Keys.Order(StringComparer.Ordinal))))
                .OrderBy(t => t.Id, StringComparer.Ordinal).ThenBy(t => t.Keys, StringComparer.Ordinal)
                .Select(t => $"({Py.Repr(t.Id)}, {t.Keys})")) + "]";
        Ensure(
            Norm(legacy.Items) == Norm(modern.Items),
            $"the legacy route returned {Norm(legacy.Items)}, the expression route {Norm(modern.Items)}");
        Ensure(
            legacy.Items.All(i => i.Keys.Order(StringComparer.Ordinal).SequenceEqual(["id", "status"])),
            $"AttributesToGet returned attribute sets {Py.Repr(legacy.Items.Select(i => i.Keys.Order(StringComparer.Ordinal).ToList()).ToList())}, expected id+status");
    }
}
