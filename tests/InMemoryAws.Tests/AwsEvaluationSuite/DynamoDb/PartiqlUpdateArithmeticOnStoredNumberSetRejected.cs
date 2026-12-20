// Translated from behavioral/dynamodb/check_partiql_update_arithmetic_on_stored_number_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-arithmetic-on-stored-number-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateArithmeticOnStoredNumberSetRejected
{
    private const string Check = "partiql-update-arithmetic-on-stored-number-set-rejected";
    private const string BadOperand = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// A PartiQL UPDATE adding to or subtracting from a stored number set is refused and leaves the
    /// item as it was, while the same arithmetic on a Number and SET_ADD on the set both apply.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-arithmetic-on-stored-number-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqns-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("ledger")));
        await ddb.PutItemAsync(table, Item(("pk", S("ledger")), ("total", N("10")), ("codes", NS("3", "7"))));

        async Task<Dictionary<string, AttributeValue>> Stored() => (await ddb.ConsistentItem(table, key))!;
        static List<string> ByInt(IEnumerable<string>? numbers) =>
            [.. (numbers ?? []).OrderBy(n => int.Parse(n, CultureInfo.InvariantCulture))];

        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET total = total + ? WHERE pk = ?",
            Parameters = [N("1"), S("ledger")],
        });
        var afterControl = await Stored();
        Ensure(
            Py.Equal(afterControl.GetValueOrDefault("total"), N("11")),
            $"adding 1 to the Number total left {Py.Repr(afterControl.GetValueOrDefault("total"))}, expected 11");

        foreach (var op in new[] { "+", "-" })
        {
            var got = (await Refusal(
                () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
                {
                    Statement = $"UPDATE \"{table}\" SET codes = codes {op} ? WHERE pk = ?",
                    Parameters = [N("1"), S("ledger")],
                }),
                answer => $"the statement was expected to be refused but ran: {answer}")).CodeAndMessage();
            Ensure(
                got == ("ValidationException", BadOperand),
                $"codes {op} 1 on a stored number set answered {Py.Repr(got)}, " +
                $"expected ('ValidationException', {Py.Repr(BadOperand)})");
            var unchanged = await Stored();
            Ensure(
                unchanged.Keys.ToHashSet().SetEquals(["pk", "total", "codes"]) && Py.Equal(unchanged["total"], N("11"))
                && ByInt(unchanged["codes"].NS).SequenceEqual(["3", "7"]),
                $"the refused codes {op} 1 changed the item to {Py.Repr(unchanged)}");
        }

        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET codes = set_add(codes, <<5>>) WHERE pk = ?",
            Parameters = [S("ledger")],
        });
        var merged = await Stored();
        Ensure(
            ByInt(merged["codes"].NS).SequenceEqual(["3", "5", "7"]),
            $"set_add of 5 left codes {Py.Repr(merged["codes"])}, expected the number set 3, 5, 7");
        Ensure(Py.Equal(merged.GetValueOrDefault("total"), N("11")), $"set_add changed total to {Py.Repr(merged.GetValueOrDefault("total"))}");
    }
}
