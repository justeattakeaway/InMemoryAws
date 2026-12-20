// Translated from behavioral/dynamodb/check_partiql_update_set_delete_on_stored_number_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-set-delete-on-stored-number-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateSetDeleteOnStoredNumberRejected
{
    private const string Check = "partiql-update-set-delete-on-stored-number-rejected";
    private const string OperandType = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// A PartiQL UPDATE applying set_delete to an attribute stored as a Number is refused and the
    /// Number keeps its value, while the same set_delete over a stored Number Set removes the member.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-set-delete-on-stored-number-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-pqsdn-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        var attempts = Math.Max(15, (int)((ctx.TimeLeftSeconds - 40.0) / 2));
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: attempts));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: attempts);

        var key = Item(("pk", S("tally-4")));
        await ddb.PutItemAsync(table, Item(("pk", S("tally-4")), ("total", N("5")), ("seen", NS("5", "9"))));

        Func<Task<ExecuteStatementResponse>> DropFive(string attr) => () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET {attr} = set_delete({attr}, <<5>>) WHERE pk = ?",
            Parameters = [S("tally-4")],
        });

        var (code, message) = (await Refusal(DropFive("total"), answer => $"the statement was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            (code, message) == ("ValidationException", OperandType),
            $"set_delete over the stored Number answered {Py.Repr(code)} {Py.Repr(message)}, " +
            $"expected ValidationException {Py.Repr(OperandType)}");
        var afterRefusal = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(afterRefusal["total"], N("5")),
            $"the refused statement left total as {Py.Repr(afterRefusal.GetValueOrDefault("total"))}, expected 5");
        Ensure(
            Sorted(afterRefusal["seen"].NS).SequenceEqual(["5", "9"]),
            $"the refused statement left seen as {Py.Repr(afterRefusal.GetValueOrDefault("seen"))}, expected {{5, 9}}");

        await DropFive("seen")();
        var final = await ddb.ConsistentItem(table, key);
        var expected = Item(("pk", S("tally-4")), ("total", N("5")), ("seen", NS("9")));
        Ensure(
            Py.Equal(final, expected),
            $"after set_delete over the stored Number Set a consistent read returned {Py.Repr(final)}, " +
            $"expected {Py.Repr(expected)}");
    }
}
