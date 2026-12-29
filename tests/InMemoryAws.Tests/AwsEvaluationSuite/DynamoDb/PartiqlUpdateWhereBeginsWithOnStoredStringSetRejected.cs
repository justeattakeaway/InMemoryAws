// Translated from behavioral/dynamodb/check_partiql_update_where_begins_with_on_stored_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-begins-with-on-stored-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereBeginsWithOnStoredStringSetRejected
{
    private const string Check = "partiql-update-where-begins-with-on-stored-string-set-rejected";

    /// <summary>
    /// In a PartiQL UPDATE, begins_with on a stored String Set is false even when every member has
    /// the prefix, so the write is refused; contains() of one member on the same set lets it through.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.contains.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-begins-with-on-stored-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbwss-");
        await ddb.CreateKeyedTable(table, "ticket", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("ticket", S("T-4410")));
        string[] labels = ["ops-db", "ops-net"];
        await ddb.PutItemAsync(table, key.Plus(("labels", SS(labels)), ("state", S("open"))));

        Task<ExecuteStatementResponse> CloseWhere(string predicate, string operand) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"UPDATE \"{table}\" SET \"state\" = 'closed' " +
                    $"WHERE ticket = ? AND {predicate}",
                Parameters = [key["ticket"], S(operand)],
            });

        var got = (await Refusal(
            () => CloseWhere("begins_with(labels, ?)", "ops-"),
            output => $"the statement was expected to be refused but returned {output}")).CodeAndMessage();
        Ensure(
            got == ConditionFailed,
            $"begins_with on a String Set whose members all start with 'ops-' answered {Py.Repr(got)}");
        var held = (await ddb.ConsistentItem(table, key))!["state"];
        Ensure(Py.Equal(held, S("open")), $"the refused UPDATE moved state to {Py.Repr(held)}");

        await CloseWhere("contains(labels, ?)", "ops-net");
        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(item["state"], S("closed")),
            $"contains of a member held but state is {Py.Repr(item["state"])}");
        Ensure(
            Sorted(item["labels"].SS).SequenceEqual(labels),
            $"the String Set changed to {Py.Repr(Sorted(item["labels"].SS))}");
    }
}
