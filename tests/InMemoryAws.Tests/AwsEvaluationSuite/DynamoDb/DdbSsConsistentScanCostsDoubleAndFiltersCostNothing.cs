// Translated from behavioral/dynamodb/check_ddb_ss_consistent_scan_costs_double_and_filters_cost_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-consistent-scan-costs-double-and-filters-cost-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsConsistentScanCostsDoubleAndFiltersCostNothing
{
    private const string Check = "ddb-ss-consistent-scan-costs-double-and-filters-cost-nothing";

    /// <summary>
    /// A strongly consistent scan consumes exactly twice the eventually consistent one, and
    /// Select=COUNT, a FilterExpression or a projection (applied after the read) reduce nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-consistent-scan-costs-double-and-filters-cost-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "rcu");

        async Task<double> Units(Action<ScanRequest>? configure = null)
        {
            var request = new ScanRequest { TableName = name, ReturnConsumedCapacity = ReturnConsumedCapacity.TOTAL };
            configure?.Invoke(request);
            var resp = await ddb.ScanAsync(request);
            var cap = resp.ConsumedCapacity;
            Ensure(cap?.TableName == name, $"ConsumedCapacity is {Py.Repr(cap?.TableName)}, expected one for {Py.Repr(name)}");
            return cap!.CapacityUnits ?? 0;
        }

        // Ratios only: absolute units depend on the table's partition count.
        var eventual = await Units();
        var strong = await Units(r => r.ConsistentRead = true);
        Ensure(eventual > 0, $"an eventually consistent scan of five items consumed {Py.Repr(eventual)} units");
        Ensure(
            strong == 2 * eventual,
            $"a strongly consistent scan consumed {Py.Repr(strong)} units, expected exactly twice the " +
            $"eventual {Py.Repr(eventual)}");
        var variants = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Select=COUNT"] = await Units(r =>
            {
                r.ConsistentRead = true;
                r.Select = Select.COUNT;
            }),
            ["filter matching nothing"] = await Units(r =>
            {
                r.ConsistentRead = true;
                r.FilterExpression = "#s = :z";
                r.ExpressionAttributeNames = Names(("#s", "status"));
                r.ExpressionAttributeValues = Item((":z", S("zzz")));
            }),
        };
        Ensure(
            variants.Values.All(v => v == strong),
            $"post-read reductions changed the cost: {Py.Repr(variants)}, expected {Py.Repr(strong)} for each");
        var projected = await Units(r => r.ProjectionExpression = "id");
        Ensure(
            projected == eventual,
            $"a projected eventual scan consumed {Py.Repr(projected)}, the unprojected one {Py.Repr(eventual)}");
    }
}
