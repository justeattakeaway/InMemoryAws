// Translated from behavioral/dynamodb/check_partiql_update_where_begins_with_number_set_parameter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-begins-with-number-set-parameter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereBeginsWithNumberSetParameterRejected
{
    private const string Check = "partiql-update-where-begins-with-number-set-parameter-rejected";

    /// <summary>
    /// A PartiQL UPDATE whose begins_with takes a Number Set parameter is refused with
    /// ValidationException; on a stored Number Set the condition is false, and on a String it applies.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-begins-with-number-set-parameter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbw-");
        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var sku = S("bolt-m12");
        var stored = Item(("sku", sku), ("label", S("12-hex-zinc")), ("widths", NS("8", "12")), ("state", S("draft")));
        await ddb.PutItemAsync(table, stored);

        Task<ExecuteStatementResponse> Promote(string path, AttributeValue prefix, string state) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement =
                    $"UPDATE \"{table}\" SET \"state\" = ? " +
                    $"WHERE \"sku\" = ? AND begins_with(\"{path}\", ?)",
                Parameters = [S(state), sku, prefix],
            });

        static string Accepted(string output) => $"the statement was expected to be refused but returned {output}";

        var got = (await Refusal(() => Promote("label", NS("12"), "set-prefix"), Accepted)).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Incorrect operand type for operator or function; operator or function: begins_with, " +
                "operand type: NS"),
            $"begins_with with a Number Set parameter answered {Py.Repr(got)}");
        var afterRefusal = await ddb.ConsistentItem(table, Item(("sku", sku)));
        Ensure(Py.Equal(afterRefusal, stored), $"the refused statement changed the item to {Py.Repr(afterRefusal)}");

        var onSet = (await Refusal(() => Promote("widths", S("1"), "on-set"), Accepted)).CodeAndMessage();
        Ensure(
            onSet == ConditionFailed,
            $"begins_with on a stored Number Set with a String prefix answered {Py.Repr(onSet)}");

        // The legal neighbour: the same statement with a String prefix of the String attribute.
        await Promote("label", S("12-hex"), "live");
        var item = await ddb.ConsistentItem(table, Item(("sku", sku)));
        Ensure(
            Py.Equal(item, stored.Plus(("state", S("live")))),
            $"the String-prefix UPDATE left {Py.Repr(item)}, expected only state changed to 'live'");
    }
}
