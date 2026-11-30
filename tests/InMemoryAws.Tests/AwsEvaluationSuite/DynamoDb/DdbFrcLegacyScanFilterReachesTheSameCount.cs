// Translated from behavioral/dynamodb/check_ddb_frc_legacy_scan_filter_reaches_the_same_count.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-legacy-scan-filter-reaches-the-same-count</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcLegacyScanFilterReachesTheSameCount
{
    private const string Check = "ddb-frc-legacy-scan-filter-reaches-the-same-count";

    private static Dictionary<string, Condition> LegacyFilter() => new(StringComparer.Ordinal)
    {
        ["tag"] = new Condition { AttributeValueList = [S("")], ComparisonOperator = ComparisonOperator.EQ },
        ["ResolvedAt"] = new Condition { AttributeValueList = [N("0")], ComparisonOperator = ComparisonOperator.GT },
    };

    /// <summary>
    /// ScanFilter {tag EQ '', ResolvedAt GT 0} with ConditionalOperator AND counts the same 2 of 3.
    /// The legacy ScanFilter parameter is a separate request path through the service: an emulator
    /// that implements only FilterExpression either rejects it or ignores it (Count 3).
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-legacy-scan-filter-reaches-the-same-count")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "leg");
        await Seed(ctx, name);
        var seedCount = SeedItems().Length;
        var unfiltered = await Scan(ddb, name, r => r.Select = Select.COUNT);
        Ensure(
            unfiltered.Count == seedCount && seedCount == 3,
            $"the unfiltered positive control counted {unfiltered.Count}, expected " +
            $"{seedCount} — the filtered Count below is only meaningful against this baseline");
        var res = await Scan(ddb, name, r =>
        {
            r.Select = Select.COUNT;
            r.ConditionalOperator = ConditionalOperator.AND;
            r.ScanFilter = LegacyFilter();
        });
        Ensure(
            (res.Count, res.Scanned) == (Match.Count, seedCount),
            $"the ScanFilter route reports Count {res.Count} / ScannedCount {res.Scanned}, " +
            $"expected {Match.Count} / {seedCount}");
        var items = await Scan(ddb, name, r =>
        {
            r.ConditionalOperator = ConditionalOperator.AND;
            r.ScanFilter = LegacyFilter();
        });
        Ensure(Ids(items.Items).SequenceEqual(Match), $"the ScanFilter route returned {TupleRepr(Ids(items.Items))}");
    }
}
