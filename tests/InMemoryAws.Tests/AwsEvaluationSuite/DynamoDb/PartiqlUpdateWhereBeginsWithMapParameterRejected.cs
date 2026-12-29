// Translated from behavioral/dynamodb/check_partiql_update_where_begins_with_map_parameter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-begins-with-map-parameter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereBeginsWithMapParameterRejected
{
    private const string Check = "partiql-update-where-begins-with-map-parameter-rejected";

    /// <summary>
    /// A PartiQL UPDATE whose WHERE begins_with takes a Map parameter is refused with
    /// ValidationException and changes nothing; a String parameter runs the same UPDATE.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-begins-with-map-parameter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qlbw-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("shelf-12")));
        var seeded = key.Plus(("title", S("copper-kettle")), ("count", N("3")));
        await ddb.PutItemAsync(table, seeded);
        var statement = $"UPDATE \"{table}\" SET \"count\" = ? WHERE pk = ? AND begins_with(title, ?)";

        Task<ExecuteStatementResponse> Restock(AttributeValue prefix) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = statement,
                Parameters = [N("8"), key["pk"], prefix],
            });

        var got = (await Refusal(
            () => Restock(M(("head", S("copper")))),
            reply => $"the statement was expected to be refused but returned {reply}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Incorrect operand type for operator or function; " +
                "operator or function: begins_with, operand type: M"),
            $"a Map parameter to begins_with in a PartiQL UPDATE answered {Py.Repr(got)}");
        var kept = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(kept, seeded), $"the refused UPDATE changed the item to {Py.Repr(kept)}");

        // The legal neighbour: a String parameter the title starts with lets the UPDATE apply.
        await Restock(S("copper"));
        var updated = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(updated, seeded.Plus(("count", N("8")))),
            $"the String-parameter UPDATE left the item as {Py.Repr(updated)}");
    }
}
