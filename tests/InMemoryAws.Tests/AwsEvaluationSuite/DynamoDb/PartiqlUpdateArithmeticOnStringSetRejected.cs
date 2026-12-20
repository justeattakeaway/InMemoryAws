// Translated from behavioral/dynamodb/check_partiql_update_arithmetic_on_string_set_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-arithmetic-on-string-set-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateArithmeticOnStringSetRejected
{
    private const string Check = "partiql-update-arithmetic-on-string-set-rejected";

    /// <summary>
    /// A PartiQL UPDATE whose SET adds to or subtracts from a stored String Set is refused and
    /// changes nothing, while the same arithmetic on a Number and SET_ADD on the set both apply.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-arithmetic-on-string-set-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-qlss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0)),
            _ => "the table did not become ACTIVE before its deadline");

        var key = Item(("pk", S("member")));
        await ddb.PutItemAsync(table, Item(("pk", S("member")), ("roles", SS("reader", "writer")), ("logins", N("7"))));

        foreach (var op in new[] { "+", "-" })
        {
            var statement = $"UPDATE \"{table}\" SET roles = roles {op} 1 WHERE pk = 'member'";
            var got = (await Refusal(
                () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = statement }),
                answer => $"the statement was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                got == ("ValidationException", "An operand in the update expression has an incorrect data type"),
                $"SET roles = roles {op} 1 on a String Set answered {Py.Repr(got)}");
        }

        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Sorted(held["roles"].SS).SequenceEqual(["reader", "writer"]) && Py.Equal(held["logins"], N("7")),
            $"the refused statements changed the item to {Py.Repr(held)}");

        // Legal neighbours: the same + on a Number, and SET_ADD of a String Set to the set.
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"UPDATE \"{table}\" SET logins = logins + 1 WHERE pk = 'member'" });
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"UPDATE \"{table}\" SET roles = set_add(roles, <<'owner'>>) WHERE pk = 'member'" });
        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["logins"], N("8")), $"logins + 1 left logins at {Py.Repr(final["logins"])}");
        Ensure(Sorted(final["roles"].SS).SequenceEqual(["owner", "reader", "writer"]), $"set_add left roles as {Py.Repr(final["roles"])}");
    }
}
