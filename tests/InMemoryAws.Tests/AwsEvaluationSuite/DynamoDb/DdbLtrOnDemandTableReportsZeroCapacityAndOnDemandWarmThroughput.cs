// Translated from behavioral/dynamodb/check_ddb_ltr_on_demand_table_reports_zero_capacity_and_on_demand_warm_throughput.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.TableInventory;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ltr-on-demand-table-reports-zero-capacity-and-on-demand-warm-throughput</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbLtrOnDemandTableReportsZeroCapacityAndOnDemandWarmThroughput
{
    private const string Check = "ddb-ltr-on-demand-table-reports-zero-capacity-and-on-demand-warm-throughput";

    /// <summary>
    /// A PAY_PER_REQUEST table reports a billing summary switched at creation time, zero-unit
    /// ProvisionedThroughput, the on-demand warm-throughput baseline (12000/4000), and no
    /// OnDemandThroughput.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ltr-on-demand-table-reports-zero-capacity-and-on-demand-warm-throughput")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-ddb-ltr-od-");
        await Create(ctx, ddb, Check, name);
        var t = await Active(ddb, name);

        var summary = t.BillingModeSummary;
        Ensure(
            summary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"BillingModeSummary is {Py.Repr(summary?.BillingMode?.Value)}, expected BillingMode PAY_PER_REQUEST");
        Ensure(
            summary!.LastUpdateToPayPerRequestDateTime == t.CreationDateTime,
            $"a table created on-demand switched at {Py.Repr(summary.LastUpdateToPayPerRequestDateTime)}, " +
            $"expected its creation time {Py.Repr(t.CreationDateTime)}");
        var pt = t.ProvisionedThroughput;
        Ensure(pt is not null, "an on-demand table must still carry ProvisionedThroughput (with zero units)");
        Ensure(
            pt.ReadCapacityUnits == 0 && pt.WriteCapacityUnits == 0 && pt.NumberOfDecreasesToday == 0,
            $"ProvisionedThroughput is {Py.Repr((pt.ReadCapacityUnits, pt.WriteCapacityUnits, pt.NumberOfDecreasesToday))}, expected 0 read / 0 write / 0 decreases");
        var wt = t.WarmThroughput;
        Ensure(
            wt?.ReadUnitsPerSecond == 12000 && wt.WriteUnitsPerSecond == 4000,
            $"WarmThroughput is {Py.Repr((wt?.ReadUnitsPerSecond, wt?.WriteUnitsPerSecond))}, expected the on-demand baseline 12000 reads / 4000 writes");
        Ensure(
            t.OnDemandThroughput is null,
            $"no maximum was requested, yet describe reports OnDemandThroughput {Py.Repr((t.OnDemandThroughput?.MaxReadRequestUnits, t.OnDemandThroughput?.MaxWriteRequestUnits))}");
    }
}
