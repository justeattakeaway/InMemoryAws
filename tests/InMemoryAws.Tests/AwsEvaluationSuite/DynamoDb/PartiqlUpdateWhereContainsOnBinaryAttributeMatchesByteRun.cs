// Translated from behavioral/dynamodb/check_partiql_update_where_contains_on_binary_attribute_matches_byte_run.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-contains-on-binary-attribute-matches-byte-run</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereContainsOnBinaryAttributeMatchesByteRun
{
    private const string Check = "partiql-update-where-contains-on-binary-attribute-matches-byte-run";
    private static readonly byte[] Frame = [0x00, 0x11, 0x22, 0x33, 0x44];

    /// <summary>
    /// A PartiQL UPDATE whose WHERE holds contains(binaryAttr, ?) writes for a contiguous byte run
    /// of the stored Binary value and refuses bytes that appear in it only apart.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.contains.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-contains-on-binary-attribute-matches-byte-run")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqcb-");
        await ddb.CreateKeyedTable(table, "probe", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("probe", S("sensor-3")));
        await ddb.PutItemAsync(table, key.Plus(("frame", B(Frame)), ("seen", N("0"))));

        Task<ExecuteStatementResponse> CountIfContains(byte[] needle) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"UPDATE \"{table}\" SET seen = seen + 1 " +
                    "WHERE probe = ? AND contains(frame, ?)",
                Parameters = [key["probe"], B(needle)],
            });

        await CountIfContains([0x22, 0x33]);
        var first = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(first, key.Plus(("frame", B(Frame)), ("seen", N("1")))),
            $"contains with an inner byte run left the item as {Py.Repr(first)}");

        var got = (await Refusal(
            () => CountIfContains([0x11, 0x33]),
            output => $"the statement was expected to be refused but returned {output}")).CodeAndMessage();
        Ensure(got == ConditionFailed, $"contains with bytes present only apart answered {Py.Repr(got)}");
        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, first), $"a refused UPDATE changed the item to {Py.Repr(held)}");

        await CountIfContains(Frame);
        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, key.Plus(("frame", B(Frame)), ("seen", N("2")))),
            $"contains with the whole stored value left the item as {Py.Repr(final)}");
    }
}
