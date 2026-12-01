// Translated from behavioral/dynamodb/check_ddb_gsi_index_arns_and_throughput_are_derived_per_index.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-index-arns-and-throughput-are-derived-per-index</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiIndexArnsAndThroughputAreDerivedPerIndex
{
    private const string Check = "ddb-gsi-index-arns-and-throughput-are-derived-per-index";

    /// <summary>
    /// Every index gets its OWN derived ARN and its own zeroed throughput, size and item count.
    /// Six indexes on one table must keep six distinct ARNs, each derived as
    /// &lt;table ARN&gt;/index/&lt;name&gt;, rather than one shared ARN or a copied throughput block.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_GlobalSecondaryIndexDescription.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-index-arns-and-throughput-are-derived-per-index")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-arn-");

        var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
        var gsis = desc.GlobalSecondaryIndexes ?? [];
        Ensure(gsis.Count == Indexes.Count, $"expected {Indexes.Count} indexes, got {gsis.Count}");
        var arns = gsis.ToDictionary(g => g.IndexName, g => g.IndexArn, StringComparer.Ordinal);
        var want = Indexes.ToDictionary(i => i.Name, i => desc.TableArn + "/index/" + i.Name, StringComparer.Ordinal);
        Ensure(
            arns.Count == want.Count && want.All(w => arns.TryGetValue(w.Key, out var arn) && arn == w.Value),
            $"the index ARNs are {Py.Repr(arns)}, expected each derived from the table ARN as {Py.Repr(want)}");
        Ensure(
            arns.Values.Distinct(StringComparer.Ordinal).Count() == Indexes.Count,
            $"the six indexes share ARNs: {Py.Repr(arns.Values.Order(StringComparer.Ordinal))}");
        foreach (var gsi in gsis)
        {
            var throughput = gsi.ProvisionedThroughput;
            Ensure(
                (throughput?.ReadCapacityUnits, throughput?.WriteCapacityUnits) == (0L, 0L),
                $"index {Py.Repr(gsi.IndexName)} on an on-demand table reports throughput {Py.Repr(Throughput(throughput))}, " +
                "expected both capacity units 0");
            Ensure(
                (gsi.ItemCount, gsi.IndexSizeBytes) == (0L, 0L),
                $"index {Py.Repr(gsi.IndexName)} on a table with no writes reports " +
                $"({Py.Repr(gsi.ItemCount)}, {Py.Repr(gsi.IndexSizeBytes)}), expected (0, 0)");
        }
    }

    private static Dictionary<string, object?>? Throughput(ProvisionedThroughputDescription? throughput) => throughput is null
        ? null
        : new(StringComparer.Ordinal)
        {
            ["NumberOfDecreasesToday"] = throughput.NumberOfDecreasesToday,
            ["ReadCapacityUnits"] = throughput.ReadCapacityUnits,
            ["WriteCapacityUnits"] = throughput.WriteCapacityUnits,
        };
}
