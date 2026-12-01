// Translated from behavioral/dynamodb/check_ddb_gsi_table_defaults_applied_and_undeclared_blocks_absent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-table-defaults-applied-and-undeclared-blocks-absent</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiTableDefaultsAppliedAndUndeclaredBlocksAbsent
{
    private const string Check = "ddb-gsi-table-defaults-applied-and-undeclared-blocks-absent";

    /// <summary>
    /// The documented WarmThroughput default applies to the table and, independently, to each of
    /// six indexes; an index's undeclared OnDemandThroughput cap stays absent though every index
    /// already carries its own throughput and size.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_WarmThroughput.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-table-defaults-applied-and-undeclared-blocks-absent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-dflt-");

        var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
        const string warm = "{'ReadUnitsPerSecond': 12000, 'WriteUnitsPerSecond': 4000, 'Status': 'ACTIVE'}";
        var tableWarm = desc.WarmThroughput is { } t
            ? Warm(t.ReadUnitsPerSecond, t.WriteUnitsPerSecond, t.Status?.Value)
            : "None";
        Ensure(tableWarm == warm, $"the table's WarmThroughput is {tableWarm}, expected the default {warm}");
        var gsis = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(g => g.IndexName, StringComparer.Ordinal);
        var wantNames = Indexes.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        Ensure(
            wantNames.SetEquals(gsis.Keys),
            $"the table reports indexes {Py.Repr(gsis.Keys.Order(StringComparer.Ordinal))}, expected exactly {Py.Repr(wantNames.Order(StringComparer.Ordinal))}");
        var badWarm = gsis
            .Select(g => (g.Key, Warm: g.Value.WarmThroughput is { } w ? Warm(w.ReadUnitsPerSecond, w.WriteUnitsPerSecond, w.Status?.Value) : "None"))
            .Where(g => g.Warm != warm)
            .ToList();
        Ensure(
            badWarm.Count == 0,
            "the default is not applied independently to every index -- " +
            $"{{{string.Join(", ", badWarm.Select(b => $"{Py.Repr(b.Key)}: {b.Warm}"))}}} diverge from " +
            $"the table-wide default {warm}");
        List<string> invented = [.. gsis.Where(g => g.Value.OnDemandThroughput is not null).Select(g => g.Key).Order(StringComparer.Ordinal)];
        Ensure(
            invented.Count == 0,
            $"index(es) {Py.Repr(invented)} carry an undeclared OnDemandThroughput block though nobody " +
            "requested a per-index cap");
    }

    /// <summary>A WarmThroughput description as boto3's dict repr, members in wire order.</summary>
    private static string Warm(long? read, long? write, string? status) =>
        $"{{'ReadUnitsPerSecond': {Py.Repr(read)}, 'WriteUnitsPerSecond': {Py.Repr(write)}, 'Status': {Py.Repr(status)}}}";
}
