// Translated from behavioral/dynamodb/check_partiql_update_list_append_on_stored_boolean_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-list-append-on-stored-boolean-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateListAppendOnStoredBooleanRejected
{
    private const string Check = "partiql-update-list-append-on-stored-boolean-rejected";
    private const string OperandType = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// A PartiQL UPDATE whose list_append names an attribute stored as a Boolean is refused and
    /// leaves the item as it was, while the same statement over a stored List appends.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-list-append-on-stored-boolean-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-pqlab-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        var attempts = Math.Max(15, (int)((ctx.TimeLeftSeconds - 40.0) / 2));
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: attempts));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: attempts);

        var key = Item(("pk", S("lamp-7")));
        var stored = Item(("pk", S("lamp-7")), ("lit", Bool(true)), ("log", L(N("1"))));
        await ddb.PutItemAsync(table, stored);

        Func<Task<ExecuteStatementResponse>> AppendTo(string attr) => () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET {attr} = list_append({attr}, ?) WHERE pk = ?",
            Parameters = [L(N("2")), S("lamp-7")],
        });

        var (code, message) = (await Refusal(AppendTo("lit"), answer => $"the statement was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", OperandType),
            $"list_append over the stored Boolean answered {Py.Repr(code)} {Py.Repr(message)}, " +
            $"expected ValidationException {Py.Repr(OperandType)}");
        var afterRefusal = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(afterRefusal, stored), $"the refused statement changed the item to {Py.Repr(afterRefusal)}, expected {Py.Repr(stored)}");

        await AppendTo("log")();
        var final = await ddb.ConsistentItem(table, key);
        var expected = Item(("pk", S("lamp-7")), ("lit", Bool(true)), ("log", L(N("1"), N("2"))));
        Ensure(
            Py.Equal(final, expected),
            $"after list_append over the stored List a consistent read returned {Py.Repr(final)}, " +
            $"expected {Py.Repr(expected)}");
    }
}
