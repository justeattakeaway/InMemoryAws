// Translated from behavioral/dynamodb/check_execute_statement_is_not_missing_holds_for_a_false_boolean.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-is-not-missing-holds-for-a-false-boolean</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementIsNotMissingHoldsForAFalseBoolean
{
    private const string Check = "execute-statement-is-not-missing-holds-for-a-false-boolean";

    /// <summary>
    /// A PartiQL UPDATE whose WHERE says a BOOL attribute holding false IS NOT MISSING applies, since
    /// presence is not truthiness; on an item lacking it the UPDATE fails, and IS MISSING applies there.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-functions.missing.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-statement-is-not-missing-holds-for-a-false-boolean")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-exs-bool-");
        await ddb.CreateKeyedTable(table, "device", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.UntilActive(table, Cap(ctx, 180.0, 60.0, 10.0), current => $"table status was {Py.Repr(current)} when the wait ran out");

        await ddb.PutItemAsync(table, Item(("device", S("lamp")), ("muted", Bool(false)), ("version", N("1"))));
        await ddb.PutItemAsync(table, Item(("device", S("fan")), ("version", N("1"))));

        Task<ExecuteStatementResponse> Bump(string device, string clause) => ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = $"UPDATE \"{table}\" SET \"version\" = \"version\" + 1 " +
                $"WHERE \"device\" = ? AND \"muted\" {clause}",
            Parameters = [S(device)],
        });

        async Task<AttributeValue?> Version(string device) =>
            (await ddb.ConsistentItem(table, Item(("device", S(device)))))?.GetValueOrDefault("version");

        await Bump("lamp", "IS NOT MISSING");
        var lamp = await Version("lamp");
        Ensure(Py.Equal(lamp, N("2")), $"IS NOT MISSING on a false BOOL left version at {Py.Repr(lamp)}");

        var got = await RefusedWith(
            () => Bump("fan", "IS NOT MISSING"),
            result => $"the statement was expected to fail its condition but applied: {result}");
        Ensure(got == ConditionFailed, $"IS NOT MISSING on an absent attribute answered {Py.Repr(got)}");
        var fan = await Version("fan");
        Ensure(Py.Equal(fan, N("1")), $"the failed UPDATE still moved version to {Py.Repr(fan)}");

        await Bump("fan", "IS MISSING");
        fan = await Version("fan");
        Ensure(Py.Equal(fan, N("2")), $"IS MISSING on an absent attribute left version at {Py.Repr(fan)}");
    }
}
