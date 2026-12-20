// Translated from behavioral/dynamodb/check_partiql_update_nested_path_under_stored_boolean_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-nested-path-under-stored-boolean-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateNestedPathUnderStoredBooleanRejected
{
    private const string Check = "partiql-update-nested-path-under-stored-boolean-rejected";
    private const string BadPath = "The document path provided in the update expression is invalid for update";

    /// <summary>
    /// A PartiQL UPDATE that SETs a nested path under an attribute stored as a Boolean is refused
    /// as an invalid document path and changes nothing; the same nested SET under a Map applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-nested-path-under-stored-boolean-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-pqnpb-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        var attempts = Math.Max(15, (int)((ctx.TimeLeftSeconds - 40.0) / 2));
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: attempts));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: attempts);

        var key = Item(("pk", S("valve-12")));
        var stored = Item(("pk", S("valve-12")), ("engaged", Bool(false)), ("settings", M(("zone", S("north")))));
        await ddb.PutItemAsync(table, stored);

        Func<Task<ExecuteStatementResponse>> SetNested(string parent) => () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET \"{parent}\".\"since\" = ? WHERE \"pk\" = ?",
            Parameters = [N("42"), S("valve-12")],
        });

        var (code, message) = (await Refusal(SetNested("engaged"), answer => $"the statement was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", BadPath),
            $"SET engaged.since with engaged stored as a Boolean answered {Py.Repr(code)} {Py.Repr(message)}, " +
            $"expected ValidationException {Py.Repr(BadPath)}");
        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(afterRefusal, stored), $"the refused statement changed the item to {Py.Repr(afterRefusal)}, expected {Py.Repr(stored)}");

        await SetNested("settings")();
        var final = await ddb.ConsistentItem(table, key);
        var expected = Item(("pk", S("valve-12")), ("engaged", Bool(false)), ("settings", M(("zone", S("north")), ("since", N("42")))));
        Ensure(
            Py.Equal(final, expected),
            $"after SET settings.since under the stored Map a consistent read returned {Py.Repr(final)}, " +
            $"expected {Py.Repr(expected)}");
    }
}
