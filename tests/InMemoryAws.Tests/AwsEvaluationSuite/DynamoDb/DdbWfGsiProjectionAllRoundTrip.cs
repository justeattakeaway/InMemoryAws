// Translated from behavioral/dynamodb/check_ddb_wf_gsi_projection_all_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-gsi-projection-all-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfGsiProjectionAllRoundTrip
{
    private const string Check = "ddb-wf-gsi-projection-all-round-trip";

    /// <summary>
    /// A ProjectionType=ALL GSI added online via UpdateTable gets the same derived
    /// ARN, omitted NonKeyAttributes and zeroed throughput/size as one created with the table.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-gsi-projection-all-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-gsial-");

        await ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("timestamp", ScalarAttributeType.S),
                new AttributeDefinition("workflowId", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Create = new CreateGlobalSecondaryIndexAction
                    {
                        IndexName = WfIndex,
                        KeySchema = [new KeySchemaElement("workflowId", KeyType.HASH)],
                        Projection = new Projection { ProjectionType = ProjectionType.ALL },
                    },
                },
            ],
        });

        var desc = await Poll(
            async () => (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table,
            t => t.GlobalSecondaryIndexes is { Count: > 0 } && t.GlobalSecondaryIndexes.All(g => g.IndexStatus == IndexStatus.ACTIVE),
            timeoutSeconds: 1200,
            intervalSeconds: 5.0,
            failure: last => $"index on {name} ACTIVE not met within 1200s. Last result: {Py.Repr(last.TableName)}");
        var gsis = desc.GlobalSecondaryIndexes ?? [];
        Ensure(gsis.Count == 1, $"expected exactly 1 GSI, got {gsis.Count}: {Py.Repr(gsis.Select(g => g.IndexName).ToList())}");
        var gsi = gsis[0];
        Ensure(gsi.IndexName == WfIndex, $"index name round-tripped as {Py.Repr(gsi.IndexName)}, expected 'WorkflowIndex'");
        Ensure(
            Py.Equal(KeySchemaOf(gsi.KeySchema), KeySchemaOf([new KeySchemaElement("workflowId", KeyType.HASH)])),
            $"the index key schema is {Py.Repr(KeySchemaOf(gsi.KeySchema))}; a hash-only GSI must not acquire a RANGE key");
        Ensure(
            Py.Equal(ProjectionOf(gsi.Projection), new Dictionary<string, object?> { ["ProjectionType"] = "ALL" }),
            $"Projection round-tripped as {Py.Repr(ProjectionOf(gsi.Projection))} on an index added via UpdateTable: " +
            "ProjectionType=ALL must be reported with NO NonKeyAttributes key, same as at create time");
        Ensure(
            gsi.IndexStatus == IndexStatus.ACTIVE,
            $"the index reports {Py.Repr(gsi.IndexStatus?.Value)} after the online add settled, expected ACTIVE");
        Ensure(
            gsi.IndexArn == desc.TableArn + "/index/WorkflowIndex",
            $"IndexArn {Py.Repr(gsi.IndexArn)} is not derived from TableArn {Py.Repr(desc.TableArn)} for an " +
            "index added online, not at create time");
        var ipt = gsi.ProvisionedThroughput;
        Ensure(
            (ipt.ReadCapacityUnits, ipt.WriteCapacityUnits) == (0, 0),
            $"the online-added index of an on-demand table reported throughput read {ipt.ReadCapacityUnits} / write {ipt.WriteCapacityUnits}, expected zeros");
        Ensure(
            (gsi.ItemCount, gsi.IndexSizeBytes) == (0, 0),
            "a fresh online-added index reports ItemCount/IndexSizeBytes " +
            $"({gsi.ItemCount}, {gsi.IndexSizeBytes})");
    }
}
