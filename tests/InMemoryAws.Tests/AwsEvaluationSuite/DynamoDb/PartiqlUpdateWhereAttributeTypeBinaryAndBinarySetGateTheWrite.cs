// Translated from behavioral/dynamodb/check_partiql_update_where_attribute_type_binary_and_binary_set_gate_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-attribute-type-binary-and-binary-set-gate-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereAttributeTypeBinaryAndBinarySetGateTheWrite
{
    private const string Check = "partiql-update-where-attribute-type-binary-and-binary-set-gate-the-write";

    /// <summary>
    /// A PartiQL UPDATE guarded by attribute_type applies for 'B' on a Binary and 'BS' on a
    /// Binary Set, while 'BS' on the Binary and 'B' on the set fail the write and change nothing.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.attribute_type.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-attribute-type-binary-and-binary-set-gate-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbin-");
        await ddb.CreateKeyedTable(table, "slot", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var slot = S("frame-07");
        byte[] thumb = [0x89, .. "PNG\r\n"u8];
        byte[][] tiles = [[0x01, 0x02], [0x03], [0xfe, 0xff]];
        await ddb.PutItemAsync(table, Item(("slot", slot), ("thumb", B(thumb)), ("tiles", BS(tiles)), ("stage", S("raw"))));

        Task<ExecuteStatementResponse> Restage(string path, string typeName, string stage) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement =
                    $"UPDATE \"{table}\" SET \"stage\" = ? " +
                    $"WHERE \"slot\" = ? AND attribute_type(\"{path}\", '{typeName}') " +
                    "RETURNING MODIFIED NEW *",
                Parameters = [S(stage), slot],
            });

        static string Accepted(string output) => $"the statement was expected to fail its condition but returned {output}";

        var onBinary = (await Restage("thumb", "B", "binary-ok")).Items;
        Ensure(
            Py.Equal(onBinary, new[] { Item(("stage", S("binary-ok"))) }),
            $"attribute_type(thumb, 'B') on a Binary returned {Py.Repr(onBinary)}");
        var onSet = (await Restage("tiles", "BS", "set-ok")).Items;
        Ensure(
            Py.Equal(onSet, new[] { Item(("stage", S("set-ok"))) }),
            $"attribute_type(tiles, 'BS') on a Binary Set returned {Py.Repr(onSet)}");

        var binaryAsSet = (await Refusal(() => Restage("thumb", "BS", "wrong-set"), Accepted)).CodeAndMessage();
        Ensure(binaryAsSet == ConditionFailed, $"attribute_type(thumb, 'BS') on a Binary answered {Py.Repr(binaryAsSet)}");
        var setAsBinary = (await Refusal(() => Restage("tiles", "B", "wrong-binary"), Accepted)).CodeAndMessage();
        Ensure(setAsBinary == ConditionFailed, $"attribute_type(tiles, 'B') on a Binary Set answered {Py.Repr(setAsBinary)}");

        var item = (await ddb.ConsistentItem(table, Item(("slot", slot))))!;
        Ensure(
            Py.Equal(item["stage"], S("set-ok")),
            $"after two failed conditions the stage reads {Py.Repr(item["stage"])}, expected 'set-ok'");
        Ensure(Py.Equal(item["thumb"], B(thumb)), $"the Binary reads back as {Py.Repr(item["thumb"])}");
        Ensure(
            Py.Equal(SortedBytes(item["tiles"].BS), SortedBytes(tiles)),
            $"the Binary Set reads back as {Py.Repr(item["tiles"])}");
    }
}
