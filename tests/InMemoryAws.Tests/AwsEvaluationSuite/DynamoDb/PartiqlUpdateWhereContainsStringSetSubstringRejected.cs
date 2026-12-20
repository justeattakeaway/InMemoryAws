// Translated from behavioral/dynamodb/check_partiql_update_where_contains_string_set_substring_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-update-where-contains-string-set-substring-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlUpdateWhereContainsStringSetSubstringRejected
{
    private const string Check = "partiql-update-where-contains-string-set-substring-rejected";

    /// <summary>
    /// In a PartiQL UPDATE's WHERE, contains on a string set matches a whole member only: a
    /// member's prefix fails the write condition with the item unchanged, the full member applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-update-where-contains-string-set-substring-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqlss-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("pk", S("kite-12")));
        await ddb.PutItemAsync(table, Item(("pk", S("kite-12")), ("hues", SS("crimson", "teal")), ("picked", S("none"))));

        Task<ExecuteStatementResponse> PickIf(string needle, string mark, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"UPDATE \"{table}\" SET \"picked\" = ? WHERE \"pk\" = ? AND contains(\"hues\", ?)",
                Parameters = [S(mark), S("kite-12"), S(needle)],
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        // Positive control: a whole member satisfies contains on the set.
        await PickIf("crimson", "whole-member");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(stored.GetValueOrDefault("picked"), S("whole-member")),
            $"contains(hues, 'crimson') did not apply the UPDATE; picked is {Py.Repr(stored.GetValueOrDefault("picked"))}");

        var refused = await Refusal(
            () => PickIf("crim", "prefix", ReturnValuesOnConditionCheckFailure.ALL_OLD),
            output => $"the statement applied although its WHERE should be false: {output}");
        var got = refused.CodeAndMessage();
        Ensure(
            got == ("ConditionalCheckFailedException", "The conditional request failed"),
            $"contains(hues, 'crim') on a string set answered {Py.Repr(got)}");
        var old = refused.OldItem() ?? [];
        Ensure(
            Py.Equal(old.GetValueOrDefault("picked"), S("whole-member")),
            $"the failed condition reported old picked {Py.Repr(old.GetValueOrDefault("picked"))}, expected 'whole-member'");
        var after = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(after.GetValueOrDefault("picked"), S("whole-member")),
            $"a member prefix still changed picked to {Py.Repr(after.GetValueOrDefault("picked"))}");
        Ensure(
            after["hues"].SS.ToHashSet().SetEquals(["crimson", "teal"]),
            $"hues reads {Py.Repr(after["hues"])} after the refused UPDATE, expected crimson and teal");
    }
}
