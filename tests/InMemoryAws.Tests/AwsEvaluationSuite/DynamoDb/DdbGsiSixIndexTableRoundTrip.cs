// Translated from behavioral/dynamodb/check_ddb_gsi_six_index_table_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.GsiEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-gsi-six-index-table-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbGsiSixIndexTableRoundTrip
{
    private const string Check = "ddb-gsi-six-index-table-round-trip";

    /// <summary>
    /// All six declared indexes round-trip independently, each with its own key schema, ALL
    /// projection and ACTIVE status, mixed S and N sort keys and no others -- and AttributeDefinitions
    /// holds exactly the six key attributes, excluding the unindexed <c>Description</c>.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-gsi-six-index-table-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await CreateTable(ctx, Check, "sim2real-ddbgsi-cfg-");

        var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
        var gsis = (desc.GlobalSecondaryIndexes ?? []).ToDictionary(g => g.IndexName, StringComparer.Ordinal);
        var wantNames = Indexes.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        Ensure(
            wantNames.SetEquals(gsis.Keys),
            $"the table reports indexes {Py.Repr(gsis.Keys.Order(StringComparer.Ordinal))}, expected exactly {Py.Repr(wantNames.Order(StringComparer.Ordinal))}");
        foreach (var index in Indexes)
        {
            var wantSchema = KeySchemaOf(index);
            var gotSchema = gsis[index.Name].KeySchema;
            Ensure(
                SchemaRepr(gotSchema) == SchemaRepr(wantSchema),
                $"index {Py.Repr(index.Name)} came back with key schema {SchemaRepr(gotSchema)}, expected " +
                $"{SchemaRepr(wantSchema)} -- HASH first, and a hash-only index must not acquire a RANGE key");
            var projection = gsis[index.Name].Projection;
            Ensure(
                projection?.ProjectionType == ProjectionType.ALL && projection.NonKeyAttributes is null,
                $"index {Py.Repr(index.Name)} reports projection {ProjectionRepr(projection)}, expected " +
                "ProjectionType=ALL with no NonKeyAttributes key");
            Ensure(
                gsis[index.Name].IndexStatus == IndexStatus.ACTIVE,
                $"index {Py.Repr(index.Name)} reports {Py.Repr(gsis[index.Name].IndexStatus?.Value)} on a table that reached " +
                "ACTIVE; indexes created WITH the table are active with it");
        }

        var attrs = desc.AttributeDefinitions.ToDictionary(a => a.AttributeName, a => a.AttributeType.Value, StringComparer.Ordinal);
        var wantAttrs = Attrs.ToDictionary(a => a.Name, a => a.Type, StringComparer.Ordinal);
        Ensure(
            attrs.Count == wantAttrs.Count && wantAttrs.All(a => attrs.TryGetValue(a.Key, out var t) && t == a.Value),
            $"AttributeDefinitions round-tripped as {Py.Repr(attrs)}, expected {Py.Repr(wantAttrs)} -- the numeric " +
            "CreationTime must stay 'N', and `Description`, which is indexed nowhere, must be absent");
        Ensure(
            SchemaRepr(desc.KeySchema) == SchemaRepr([new KeySchemaElement("ContentId", KeyType.HASH), new KeySchemaElement("TaskId", KeyType.RANGE)]),
            $"the table key schema is {SchemaRepr(desc.KeySchema)}, expected ContentId HASH + TaskId RANGE");
    }

    private static string SchemaRepr(List<KeySchemaElement> schema) =>
        Py.Repr(schema.Select(k => new Dictionary<string, object?> { ["AttributeName"] = k.AttributeName, ["KeyType"] = k.KeyType?.Value }));

    private static string ProjectionRepr(Projection? projection)
    {
        if (projection is null)
        {
            return "None";
        }

        var d = new Dictionary<string, object?> { ["ProjectionType"] = projection.ProjectionType?.Value };
        if (projection.NonKeyAttributes is not null)
        {
            d["NonKeyAttributes"] = projection.NonKeyAttributes;
        }

        return Py.Repr(d);
    }
}
