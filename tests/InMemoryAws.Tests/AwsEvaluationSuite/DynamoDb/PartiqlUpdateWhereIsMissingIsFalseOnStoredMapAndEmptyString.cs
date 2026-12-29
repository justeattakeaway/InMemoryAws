// Translated from behavioral/dynamodb/check_partiql_update_where_is_missing_is_false_on_stored_map_and_empty_string.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-is-missing-is-false-on-stored-map-and-empty-string</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereIsMissingIsFalseOnStoredMapAndEmptyString
{
    private const string Check = "partiql-update-where-is-missing-is-false-on-stored-map-and-empty-string";

    /// <summary>
    /// In a PartiQL UPDATE, IS MISSING is false for a stored empty Map and an empty String, so
    /// the write fails its condition; on an item lacking both attributes the same statements apply.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.missing.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.update.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-is-missing-is-false-on-stored-map-and-empty-string")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqmis-");
        await ddb.CreateKeyedTable(table, "acct", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var holding = Item(("acct", S("kestrel")), ("prefs", M()), ("alias", S("")));
        var lacking = Item(("acct", S("plover")));
        await ddb.PutItemAsync(table, holding);
        await ddb.PutItemAsync(table, lacking);

        var prefs = M(("tz", S("UTC")), ("digest", Bool(true)));
        var alias = S("shore");

        Task<ExecuteStatementResponse> Seed(AttributeValue acct, string attr, AttributeValue value) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement =
                    $"UPDATE \"{table}\" SET \"{attr}\" = ? " +
                    $"WHERE \"acct\" = ? AND \"{attr}\" IS MISSING",
                Parameters = [value, acct],
            });

        static string Accepted(string output) => $"the statement was expected to fail its condition but returned {output}";

        var onMap = (await Refusal(() => Seed(holding["acct"], "prefs", prefs), Accepted)).CodeAndMessage();
        Ensure(onMap == ConditionFailed, $"IS MISSING on a stored empty Map answered {Py.Repr(onMap)}");
        var onString = (await Refusal(() => Seed(holding["acct"], "alias", alias), Accepted)).CodeAndMessage();
        Ensure(onString == ConditionFailed, $"IS MISSING on a stored empty String answered {Py.Repr(onString)}");
        var kept = await ddb.ConsistentItem(table, Item(("acct", holding["acct"])));
        Ensure(Py.Equal(kept, holding), $"the failed conditions rewrote the item to {Py.Repr(kept)}");

        await Seed(lacking["acct"], "prefs", prefs);
        await Seed(lacking["acct"], "alias", alias);
        var seeded = await ddb.ConsistentItem(table, Item(("acct", lacking["acct"])));
        var expected = Item(("acct", lacking["acct"]), ("prefs", prefs), ("alias", alias));
        Ensure(
            Py.Equal(seeded, expected),
            $"the applied statements left {Py.Repr(seeded)}, expected {Py.Repr(expected)}");
    }
}
