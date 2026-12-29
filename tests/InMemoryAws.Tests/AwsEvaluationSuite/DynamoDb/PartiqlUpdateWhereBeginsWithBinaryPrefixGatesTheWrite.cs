// Translated from behavioral/dynamodb/check_partiql_update_where_begins_with_binary_prefix_gates_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-begins-with-binary-prefix-gates-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereBeginsWithBinaryPrefixGatesTheWrite
{
    private const string Check = "partiql-update-where-begins-with-binary-prefix-gates-the-write";
    private static readonly byte[] Header = [0x89, .. "PNG\r\n"u8, 0x1a, (byte)'\n'];

    /// <summary>
    /// A PartiQL UPDATE whose WHERE holds begins_with(binaryAttr, ?) with a Binary parameter writes
    /// only when the parameter is a byte prefix of the stored value; another byte string refuses it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-begins-with-binary-prefix-gates-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbwb-");
        await ddb.CreateKeyedTable(table, "asset", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("asset", S("thumb-7")));
        await ddb.PutItemAsync(table, key.Plus(("header", B(Header)), ("stage", S("uploaded"))));
        var statement = $"UPDATE \"{table}\" SET stage = ? WHERE asset = ? " +
            "AND begins_with(header, ?)";

        Task<ExecuteStatementResponse> Mark(string stage, byte[] prefix) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = statement,
                Parameters = [S(stage), key["asset"], B(prefix)],
            });

        // Same length as a real prefix, last byte off by one.
        var got = (await Refusal(
            () => Mark("rejected", [0x89, .. "PNH"u8]),
            output => $"the statement was expected to be refused but returned {output}")).CodeAndMessage();
        Ensure(got == ConditionFailed, $"begins_with with a non-prefix Binary parameter answered {Py.Repr(got)}");
        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterRefusal, key.Plus(("header", B(Header)), ("stage", S("uploaded")))),
            $"a refused UPDATE changed the item to {Py.Repr(afterRefusal)}");

        await Mark("verified", Header[..4]);
        var afterPrefix = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(afterPrefix, key.Plus(("header", B(Header)), ("stage", S("verified")))),
            $"a holding Binary prefix left the item as {Py.Repr(afterPrefix)}");
    }
}
