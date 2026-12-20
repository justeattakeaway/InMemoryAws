// Translated from behavioral/dynamodb/check_partiql_set_add_onto_stored_null_attribute_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-set-add-onto-stored-null-attribute-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlSetAddOntoStoredNullAttributeRejected
{
    private const string Check = "partiql-set-add-onto-stored-null-attribute-rejected";
    private const string SetAddOnNull = "An operand in the update expression has an incorrect data type";

    /// <summary>
    /// A PartiQL UPDATE whose set_add reads an attribute stored as NULL is refused and leaves the
    /// NULL in place; the same statement applies to a String Set and once a set replaces the NULL.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-set-add-onto-stored-null-attribute-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqsetnull-");
        await ddb.CreateKeyedTable(table, "pid", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.UntilActive(table, Math.Max(30.0, ctx.TimeLeftSeconds - 60.0), status => $"table {Py.Repr(table)} stayed {Py.Repr(status)} past the wait");

        var key = Item(("pid", S("profile-4")));
        var written = Item(("pid", S("profile-4")), ("badges", Null()), ("roles", SS("reader")));
        await ddb.PutItemAsync(table, written);

        string Statement(string attr) => $"UPDATE \"{table}\" SET {attr} = set_add({attr}, <<'editor'>>) WHERE pid = 'profile-4'";
        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        var got = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = Statement("badges") }),
            reply => $"set_add over a NULL attribute was accepted: {reply}")).CodeAndMessage();
        Ensure(
            got == ("ValidationException", SetAddOnNull),
            $"set_add over a NULL attribute answered {Py.Repr(got)}, " +
            $"expected {Py.Repr(("ValidationException", SetAddOnNull))}");
        var after = await Read();
        Ensure(Py.Equal(after, written), $"the refused statement changed the item to {Py.Repr(after)}");

        // Legal neighbour: the same statement over the stored String Set adds the member.
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = Statement("roles") });
        var grown = await Read();
        Ensure(Sorted(grown["roles"].SS).SequenceEqual(["editor", "reader"]), $"set_add over a String Set left roles as {Py.Repr(grown["roles"])}");
        Ensure(Py.Equal(grown["badges"], Null()), $"badges changed to {Py.Repr(grown["badges"])}");

        // Restore: replace the NULL with a String Set, and the refused statement now applies.
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = $"UPDATE \"{table}\" SET badges = <<'starter'>> WHERE pid = 'profile-4'" });
        await ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = Statement("badges") });
        var final = await Read();
        Ensure(
            Sorted(final["badges"].SS).SequenceEqual(["editor", "starter"]),
            $"set_add after the NULL was replaced left badges as {Py.Repr(final["badges"])}");
    }
}
