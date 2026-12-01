// Translated from behavioral/dynamodb/check_ddb_wf_composite_key_table_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-composite-key-table-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfCompositeKeyTableRoundTrip
{
    private const string Check = "ddb-wf-composite-key-table-round-trip";

    /// <summary>
    /// A composite-key on-demand table carrying a GSI on a third, index-only attribute
    /// round-trips its own key schema and attribute definitions, and the index's key schema,
    /// projection, status and ARN, through a later DescribeTable.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-composite-key-table-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-cfg-", WorkflowIndex(ProjectionType.ALL));

        var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;

        Ensure(
            Py.Equal(KeySchemaOf(desc.KeySchema), KeySchemaOf([new KeySchemaElement("id", KeyType.HASH), new KeySchemaElement("timestamp", KeyType.RANGE)])),
            $"KeySchema came back as {Py.Repr(KeySchemaOf(desc.KeySchema))} -- HASH must precede RANGE and both " +
            "attribute names must survive");
        var attrs = desc.AttributeDefinitions.ToDictionary(a => a.AttributeName, a => a.AttributeType?.Value, StringComparer.Ordinal);
        Ensure(
            Py.Equal(attrs, new Dictionary<string, string?> { ["id"] = "S", ["timestamp"] = "S", ["workflowId"] = "S" }),
            $"AttributeDefinitions round-tripped as {Py.Repr(attrs)}; only the three KEY attributes are " +
            "declarable and their types must survive");
        Ensure(
            desc.TableStatus == TableStatus.ACTIVE,
            $"table reports status {Py.Repr(desc.TableStatus?.Value)} after table_exists returned, expected ACTIVE");
        Ensure(
            desc.BillingModeSummary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"BillingModeSummary is {Py.Repr(desc.BillingModeSummary?.BillingMode?.Value)}, expected PAY_PER_REQUEST");
        var pt = desc.ProvisionedThroughput;
        Ensure(
            (pt.ReadCapacityUnits, pt.WriteCapacityUnits) == (0, 0),
            $"an on-demand table reported provisioned throughput read {pt.ReadCapacityUnits} / write {pt.WriteCapacityUnits}; both capacity units must be 0");
        Ensure(desc.ItemCount == 0, $"a table with no writes reports ItemCount {desc.ItemCount}, expected 0");
        Ensure(
            desc.TableArn.EndsWith($":table/{name}", StringComparison.Ordinal),
            $"TableArn {Py.Repr(desc.TableArn)} does not end in ':table/{name}'");
        Ensure(desc.TableName == name, $"DescribeTable echoed TableName {Py.Repr(desc.TableName)}, expected {Py.Repr(name)}");

        var gsis = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(g => g.IndexName, StringComparer.Ordinal);
        Ensure(
            gsis.Keys.SequenceEqual([WfIndex]),
            $"the table reports indexes {Py.Repr(gsis.Keys.Order(StringComparer.Ordinal).ToList())}, expected exactly ['WorkflowIndex']");
        var gsi = gsis[WfIndex];
        Ensure(
            Py.Equal(KeySchemaOf(gsi.KeySchema), KeySchemaOf([new KeySchemaElement("workflowId", KeyType.HASH)])),
            $"WorkflowIndex came back with key schema {Py.Repr(KeySchemaOf(gsi.KeySchema))}, expected a lone HASH key " +
            "on workflowId -- an index declared with no RANGE key must not acquire one");
        Ensure(
            Py.Equal(ProjectionOf(gsi.Projection), new Dictionary<string, object?> { ["ProjectionType"] = "ALL" }),
            $"WorkflowIndex reports projection {Py.Repr(ProjectionOf(gsi.Projection))}, expected ProjectionType=ALL " +
            "with no NonKeyAttributes key");
        Ensure(
            gsi.IndexStatus == IndexStatus.ACTIVE,
            $"WorkflowIndex reports {Py.Repr(gsi.IndexStatus?.Value)} on a table that reached ACTIVE; an index " +
            "created WITH the table is active with it");
        var wantArn = desc.TableArn + "/index/WorkflowIndex";
        Ensure(
            gsi.IndexArn == wantArn,
            $"WorkflowIndex's ARN is {Py.Repr(gsi.IndexArn)}, expected it derived from the table ARN as " +
            $"{Py.Repr(wantArn)}");
    }
}
