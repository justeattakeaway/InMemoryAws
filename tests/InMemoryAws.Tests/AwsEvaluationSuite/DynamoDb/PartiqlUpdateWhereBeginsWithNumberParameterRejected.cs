// Translated from behavioral/dynamodb/check_partiql_update_where_begins_with_number_parameter_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-begins-with-number-parameter-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereBeginsWithNumberParameterRejected
{
    private const string Check = "partiql-update-where-begins-with-number-parameter-rejected";

    /// <summary>
    /// A PartiQL UPDATE whose WHERE begins_with takes a Number parameter is refused and the item is
    /// unchanged; the same digits passed as a String parameter apply the SET.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.beginswith.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-begins-with-number-parameter-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qlbwn-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("invoice-77")));
        var seeded = key.Plus(("ref", S("9031-A")), ("state", S("open")));
        await ddb.PutItemAsync(table, seeded);
        var statement = $"UPDATE \"{table}\" SET state = 'paid' WHERE pk = 'invoice-77' AND begins_with(ref, ?)";

        var got = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = statement, Parameters = [N("9031")] }),
            output => $"the statement was expected to be refused but ran: {output}")).CodeAndMessage();
        Ensure(
            got == (
                "ValidationException",
                "Incorrect operand type for operator or function; operator or function: begins_with, operand type: N"),
            $"a Number parameter to begins_with in an UPDATE WHERE answered {Py.Repr(got)}");

        var held = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(held, seeded), $"the refused UPDATE changed the item to {Py.Repr(held)}, expected {Py.Repr(seeded)}");

        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = statement, Parameters = [S("9031")] });
        var paid = await ddb.ConsistentItem(table, key);
        var expected = seeded.Plus(("state", S("paid")));
        Ensure(Py.Equal(paid, expected), $"the String-parameter UPDATE left {Py.Repr(paid)}, expected {Py.Repr(expected)}");
    }
}
