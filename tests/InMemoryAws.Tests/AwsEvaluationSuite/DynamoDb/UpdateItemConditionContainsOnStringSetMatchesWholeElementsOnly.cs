// Translated from behavioral/dynamodb/check_update_item_condition_contains_on_string_set_matches_whole_elements_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-on-string-set-matches-whole-elements-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsOnStringSetMatchesWholeElementsOnly
{
    private const string Check = "update-item-condition-contains-on-string-set-matches-whole-elements-only";

    /// <summary>
    /// contains() on a String Set is true only for an exact, case-sensitive element, never for
    /// a substring of one; the same operand against a String attribute matches as a substring.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-on-string-set-matches-whole-elements-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-contains-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("profile")));
        await ddb.PutItemAsync(table, Item(
            ("id", S("profile")),
            ("roles", SS("administrator", "editor")),
            ("title", S("administrator")),
            ("hits", N("0"))));

        async Task<Dictionary<string, AttributeValue>> Bump(string path, string needle) => (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET hits = hits + :one",
            ConditionExpression = "contains(#p, :needle)",
            ExpressionAttributeNames = Names(("#p", path)),
            ExpressionAttributeValues = Item((":one", N("1")), (":needle", S(needle))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;

        async Task<string> Hits()
        {
            var item = await ddb.ConsistentItem(table, key);
            return item?.GetValueOrDefault("hits")?.N ?? "absent";
        }

        var output = await Bump("roles", "editor");
        Ensure(
            Py.Equal(output, Item(("hits", N("1")))),
            $"contains(roles, 'editor') on a set holding 'editor' should apply; UPDATED_NEW {Py.Repr(output)}");

        foreach (var needle in new[] { "admin", "Editor", "editors" })
        {
            var got = (await Refusal(
                () => Bump("roles", needle),
                answer => $"the conditional update was expected to fail but applied: {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(got, ConditionFailed),
                $"contains(roles, {Py.Repr(needle)}) on the set {{'administrator', 'editor'}} gave {Py.Repr(got)}, " +
                $"expected {Py.Repr(ConditionFailed)}");
            var hits = await Hits();
            Ensure(
                hits == "1",
                $"after the failed contains(roles, {Py.Repr(needle)}) hits is {Py.Repr(hits)}, expected '1' unchanged");
        }

        // Legal neighbour: the same substring operand against a String attribute is a substring test.
        output = await Bump("title", "admin");
        Ensure(
            Py.Equal(output, Item(("hits", N("2")))),
            $"contains(title, 'admin') on the String 'administrator' should apply; UPDATED_NEW {Py.Repr(output)}");

        var final = await ddb.ConsistentItem(table, key) ?? [];
        Ensure(Py.Equal(final.GetValueOrDefault("hits"), N("2")), $"final hits is {Py.Repr(final.GetValueOrDefault("hits"))}, expected 2");
        Ensure(
            Py.Equal(Sorted(final.GetValueOrDefault("roles")?.SS), new[] { "administrator", "editor" }),
            $"the condition reads must not change the set; roles is {Py.Repr(final.GetValueOrDefault("roles"))}");
    }
}
