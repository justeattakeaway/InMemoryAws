// Translated from behavioral/dynamodb/check_partiql_delete_where_attribute_exists_on_nested_map_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-delete-where-attribute-exists-on-nested-map-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlDeleteWhereAttributeExistsOnNestedMapKey
{
    private const string Check = "partiql-delete-where-attribute-exists-on-nested-map-key";

    /// <summary>
    /// A PartiQL DELETE whose WHERE tests attribute_exists on a key inside a map attribute
    /// removes the item when the key is present, and fails the write condition when it is absent.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-delete-where-attribute-exists-on-nested-map-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqlmap-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 120);

        static Dictionary<string, AttributeValue> Settings(string owner) =>
            Item(("pk", S(owner)), ("opts", M(("units", S("metric")), ("zoom", N("3")))));

        foreach (var owner in new[] { "member-a", "member-b" })
        {
            await ddb.PutItemAsync(table, Settings(owner));
        }

        Task<ExecuteStatementResponse> DropIf(string owner, string inner, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = $"DELETE FROM \"{table}\" WHERE \"pk\" = ? AND attribute_exists(\"opts\".\"{inner}\")",
                Parameters = [S(owner)],
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        await DropIf("member-a", "units");
        var gone = await ddb.ConsistentItem(table, Item(("pk", S("member-a"))));
        Ensure(gone is null, $"DELETE guarded by a present map key left the item {Py.Repr(gone)}");

        var refused = await Refusal(
            () => DropIf("member-b", "locale", ReturnValuesOnConditionCheckFailure.ALL_OLD),
            output => $"the statement applied although its WHERE should be false: {output}");
        var got = refused.CodeAndMessage();
        Ensure(
            got == ("ConditionalCheckFailedException", "The conditional request failed"),
            $"attribute_exists on an absent map key answered {Py.Repr(got)}");
        Ensure(
            Py.Equal(refused.OldItem(), Settings("member-b")),
            $"the failed condition reported old item {Py.Repr(refused.OldItem())}, " +
            $"expected {Py.Repr(Settings("member-b"))}");
        var kept = await ddb.ConsistentItem(table, Item(("pk", S("member-b"))));
        Ensure(
            Py.Equal(kept, Settings("member-b")),
            $"after the refused DELETE the item reads {Py.Repr(kept)}, " +
            $"expected {Py.Repr(Settings("member-b"))}");
    }
}
