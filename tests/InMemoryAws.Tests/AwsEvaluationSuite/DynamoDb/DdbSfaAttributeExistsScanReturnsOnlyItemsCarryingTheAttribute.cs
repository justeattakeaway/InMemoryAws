// Translated from behavioral/dynamodb/check_ddb_sfa_attribute_exists_scan_returns_only_items_carrying_the_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-attribute-exists-scan-returns-only-items-carrying-the-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaAttributeExistsScanReturnsOnlyItemsCarryingTheAttribute
{
    private const string Check = "ddb-sfa-attribute-exists-scan-returns-only-items-carrying-the-attribute";

    /// <summary>
    /// A Scan with attribute_exists(#a) returns exactly the three items carrying the attribute (2
    /// active, 1 inactive) while ScannedCount counts all six: the filter applies after the read.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-attribute-exists-scan-returns-only-items-carrying-the-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "exists");
        await Seed(ctx, name);

        var got = await ScanExists(ddb, name);
        Ensure(Ids(got.Items).SequenceEqual(With), $"attribute_exists({Attr}) returned {TupleRepr(Ids(got.Items))}, expected exactly {TupleRepr(With)}");
        Ensure(got.Count == With.Count, $"Count is {got.Count}, expected {With.Count}");
        Ensure(
            got.Scanned == All.Count,
            $"ScannedCount is {got.Scanned}, expected {All.Count}: the filter is applied AFTER " +
            "every item is read");
        var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in got.Items)
        {
            var types = Py.Boto(item[Attr]).Keys.ToList();
            Ensure(types.SequenceEqual(["S"]), $"{Py.Repr(item["id"])} carries {Py.Repr(item[Attr])}, expected an S");
            tally[item[Attr].S] = tally.GetValueOrDefault(item[Attr].S) + 1;
        }

        var want = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in SeedItems())
        {
            if (item.TryGetValue(Attr, out var value))
            {
                want[value.S] = want.GetValueOrDefault(value.S) + 1;
            }
        }

        Ensure(
            tally.SequenceEqual(want) && want.SequenceEqual(new SortedDictionary<string, int>(StringComparer.Ordinal) { ["active"] = 2, ["inactive"] = 1 }),
            $"the returned items tally {Py.Repr(tally)}, the seed tallies {Py.Repr(want)}; expected 2 active and 1 " +
            "inactive");
    }
}
