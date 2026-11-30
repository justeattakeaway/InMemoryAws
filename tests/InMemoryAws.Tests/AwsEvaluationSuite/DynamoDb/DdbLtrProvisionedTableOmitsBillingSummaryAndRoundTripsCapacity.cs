// Translated from behavioral/dynamodb/check_ddb_ltr_provisioned_table_omits_billing_summary_and_round_trips_capacity.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-provisioned-table-omits-billing-summary-and-round-trips-capacity</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrProvisionedTableOmitsBillingSummaryAndRoundTripsCapacity
{
    private const string Check = "ddb-ltr-provisioned-table-omits-billing-summary-and-round-trips-capacity";

    /// <summary>
    /// A PROVISIONED table describes its declared 5/5 capacity, mirrors it as WarmThroughput, omits
    /// BillingModeSummary (it appears only once a table has been on-demand) and unrequested blocks.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-provisioned-table-omits-billing-summary-and-round-trips-capacity")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-prov-");
        await Create(ctx, ddb, Check, name, provisioned: true);
        var t = await Active(ddb, name);

        Ensure(t.TableStatus == TableStatus.ACTIVE, $"table status is {Py.Repr(t.TableStatus?.Value)}, expected 'ACTIVE'");
        Ensure(
            t.KeySchema.Count == 1 && t.KeySchema[0].AttributeName == "id" && t.KeySchema[0].KeyType == KeyType.HASH,
            $"key schema round-tripped as {Py.Repr(t.KeySchema.Select(k => (k.AttributeName, k.KeyType?.Value)).ToList())}");
        Ensure(
            t.AttributeDefinitions.Count == 1 && t.AttributeDefinitions[0].AttributeName == "id" && t.AttributeDefinitions[0].AttributeType == ScalarAttributeType.S,
            $"attribute definitions round-tripped as {Py.Repr(t.AttributeDefinitions.Select(a => (a.AttributeName, a.AttributeType?.Value)).ToList())}");
        var pt = t.ProvisionedThroughput;
        Ensure(
            pt.ReadCapacityUnits == 5 && pt.WriteCapacityUnits == 5 && pt.NumberOfDecreasesToday == 0,
            $"ProvisionedThroughput is {Py.Repr((pt.ReadCapacityUnits, pt.WriteCapacityUnits, pt.NumberOfDecreasesToday))}, expected 5 read / 5 write / 0 decreases");
        Ensure(
            t.BillingModeSummary is null,
            $"a PROVISIONED table must omit BillingModeSummary, got {Py.Repr(t.BillingModeSummary?.BillingMode?.Value)}");
        var wt = t.WarmThroughput;
        Ensure(
            wt?.ReadUnitsPerSecond == 5 && wt.WriteUnitsPerSecond == 5,
            $"WarmThroughput is {Py.Repr((wt?.ReadUnitsPerSecond, wt?.WriteUnitsPerSecond))}, expected it to mirror the 5/5 provisioned capacity");
        Ensure(
            t.DeletionProtectionEnabled == false,
            $"DeletionProtectionEnabled is {Py.Repr(t.DeletionProtectionEnabled)}, expected the default False");
        var present = new (string Key, bool Present)[]
        {
            ("StreamSpecification", t.StreamSpecification is not null),
            ("GlobalSecondaryIndexes", t.GlobalSecondaryIndexes is not null),
            ("LocalSecondaryIndexes", t.LocalSecondaryIndexes is not null),
            ("SSEDescription", t.SSEDescription is not null),
            ("Replicas", t.Replicas is not null),
        };
        var unrequested = present.Where(p => p.Present).Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(unrequested.Count == 0, $"describe carries blocks that were never requested: {Py.Repr(unrequested)}");
        Ensure(
            t.ItemCount == 0 && t.TableSizeBytes == 0,
            $"an empty table reports ItemCount={Py.Repr(t.ItemCount)} TableSizeBytes={Py.Repr(t.TableSizeBytes)}");
        Ensure(
            t.TableArn.Split(':')[3] == ctx.Region && t.TableArn.EndsWith($":table/{name}", StringComparison.Ordinal),
            $"TableArn {Py.Repr(t.TableArn)} does not name region {Py.Repr(ctx.Region)} and table {Py.Repr(name)}");
    }
}
