// Translated from behavioral/dynamodb/check_ddb_sfa_cli_attribute_exists_scan_derives_the_status_tally.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-cli-attribute-exists-scan-derives-the-status-tally</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaCliAttributeExistsScanDerivesTheStatusTally
{
    private const string Check = "ddb-sfa-cli-attribute-exists-scan-derives-the-status-tally";

    /// <summary>
    /// <c>aws dynamodb scan --filter-expression attribute_exists(#a)</c> returns the three seeded items
    /// carrying the attribute, byte-identical to the seed, tallying 2 active and 1 inactive.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-cli-attribute-exists-scan-derives-the-status-tally")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeTable(ctx, Check, "cli");
        await Seed(ctx, name);

        // --consistent-read: a read straight after seeding must not come back short.
        // `aws dynamodb scan --table-name <t> --filter-expression attribute_exists(#a)
        // --expression-attribute-names '{"#a": "status"}' --consistent-read --query Items --output json`
        // is this Scan, paged to the end as the CLI pages, printing every page's Items.
        var items = (await Scan(ctx.Dynamo, name, r =>
        {
            r.FilterExpression = "attribute_exists(#a)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
        })).Items;
        Ensure(Ids(items).SequenceEqual(With), $"the CLI scan returned {TupleRepr(Ids(items))}, expected {TupleRepr(With)}");
        var active = items.Count(i => i[Attr].S == "active");
        var inactive = items.Count(i => i[Attr].S == "inactive");
        Ensure(
            (items.Count, active, inactive) == (3, 2, 1),
            $"the CLI scan tallies total={items.Count} active={active} inactive={inactive}, " +
            "expected 3 / 2 / 1");
        var byId = SeedItems().ToDictionary(i => i["id"].S, StringComparer.Ordinal);
        List<string> differ = [.. items.Where(i => !Py.Equal(i, byId[i["id"].S])).Select(i => i["id"].S)];
        Ensure(differ.Count == 0, $"the CLI returned items {Py.Repr(differ)} whose bytes differ from the seed");
    }
}
