// Translated from behavioral/dynamodb/check_partiql_update_where_attribute_type_number_set_gates_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-attribute-type-number-set-gates-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereAttributeTypeNumberSetGatesTheWrite
{
    private const string Check = "partiql-update-where-attribute-type-number-set-gates-the-write";
    private static readonly decimal[] Samples = [4m, 0.25m, -9m];

    /// <summary>
    /// A PartiQL UPDATE whose WHERE adds attribute_type(path, 'NS') applies on a number-set
    /// attribute, and the same statement with 'N' is a failed write condition that changes nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-attribute-type-number-set-gates-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqlns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("pk", S("gauge-3")));
        await ddb.PutItemAsync(table, Item(("pk", S("gauge-3")), ("samples", NS("4", "0.25", "-9")), ("label", S("unchecked"))));

        Task<ExecuteStatementResponse> Relabel(string typeCode, string label, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement =
                    $"UPDATE \"{table}\" SET \"label\" = ? " +
                    $"WHERE \"pk\" = ? AND attribute_type(\"samples\", '{typeCode}') " +
                    "RETURNING ALL NEW *",
                Parameters = [S(label), S("gauge-3")],
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        var applied = (await Relabel("NS", "number-set")).Items;
        Ensure(applied.Count == 1, $"RETURNING ALL NEW * gave {Py.Repr(applied)}, expected one item");
        Ensure(
            Py.Equal(applied[0].GetValueOrDefault("label"), S("number-set")),
            $"the NS-guarded UPDATE returned label {Py.Repr(applied[0].GetValueOrDefault("label"))}, expected 'number-set'");
        Ensure(
            Numbers(applied[0]["samples"].NS).SetEquals(Samples),
            $"the guarded UPDATE returned samples {Py.Repr(applied[0]["samples"])}, expected the set unchanged");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored.GetValueOrDefault("label"), S("number-set")),
            $"after the NS-guarded UPDATE the item reads label {Py.Repr(stored.GetValueOrDefault("label"))}");

        var refused = await Refusal(
            () => Relabel("N", "scalar", ReturnValuesOnConditionCheckFailure.ALL_OLD),
            output => $"the statement applied although its WHERE should be false: {output}");
        var got = refused.CodeAndMessage();
        Ensure(
            got == ("ConditionalCheckFailedException", "The conditional request failed"),
            $"attribute_type(samples, 'N') on a number set answered {Py.Repr(got)}");
        var old = refused.OldItem() ?? [];
        Ensure(
            Py.Equal(old.GetValueOrDefault("label"), S("number-set")),
            $"the failed condition reported old label {Py.Repr(old.GetValueOrDefault("label"))}, expected 'number-set'");
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after.GetValueOrDefault("label"), S("number-set")),
            $"a false attribute_type condition still changed label to {Py.Repr(after.GetValueOrDefault("label"))}");
        Ensure(
            Numbers(after["samples"].NS).SetEquals(Samples),
            $"samples reads {Py.Repr(after["samples"])} after the refused UPDATE, expected it unchanged");
    }

    private static HashSet<decimal> Numbers(List<string> ns) => [.. ns.Select(v => decimal.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture))];
}
