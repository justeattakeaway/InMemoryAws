// Translated from behavioral/dynamodb/check_update_item_contains_on_list_of_lists_matches_whole_inner_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-contains-on-list-of-lists-matches-whole-inner-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemContainsOnListOfListsMatchesWholeInnerList
{
    private const string Check = "update-item-contains-on-list-of-lists-matches-whole-inner-list";

    /// <summary>
    /// contains() on a List of Lists matches an inner list only as a whole, equal element for element
    /// in order; a prefix, a reordering or a scalar inside an inner list does not match, but the same
    /// scalar matches once the path indexes that inner list.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-contains-on-list-of-lists-matches-whole-inner-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-lol-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        AttributeValue[] pair = [S("north"), S("east")];
        var grid = L(L(pair), L(S("south")));
        var key = Item(("id", S("grid-1")));
        await ddb.PutItemAsync(table, Spread(key, ("grid", grid)));

        Task<UpdateItemResponse> Guarded(string path, AttributeValue operand, string mark) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #m = :mark",
            ConditionExpression = $"contains({path}, :needle)",
            ExpressionAttributeNames = Names(("#g", "grid"), ("#m", "mark")),
            ExpressionAttributeValues = Item((":needle", operand), (":mark", S(mark))),
        });

        Task<(string? Code, string? Message)> RefusedGuard(string path, AttributeValue operand, string mark) => RefusedWith(
            () => Guarded(path, operand, mark),
            answer => $"expected the condition to fail, but the update applied: {answer}");

        async Task<AttributeValue?> MarkNow()
        {
            var item = (await ddb.ConsistentItem(table, key))!;
            Ensure(Py.Equal(item["grid"], grid), $"a conditional SET changed the tested list to {Py.Repr(item["grid"])}");
            return item.GetValueOrDefault("mark");
        }

        (string? Code, string? Message) got;
        foreach (var (label, operand) in new[]
        {
            ("a prefix of the inner list", L(pair[0])),
            ("the inner list reordered", L(pair[1], pair[0])),
            ("a scalar inside an inner list", S("north")),
        })
        {
            got = await RefusedGuard("#g", operand, label);
            Ensure(got == ConditionFailed, $"contains(grid, {label}): expected {Py.Repr(ConditionFailed)}, got {Py.Repr(got)}");
        }

        Ensure(await MarkNow() is null, "a contains() that failed still wrote the mark attribute");

        await Guarded("#g", L(pair), "whole-inner-list");
        Ensure(
            Py.Equal(await MarkNow(), S("whole-inner-list")),
            "contains(grid, inner list) did not apply although grid holds that list as an element");

        await Guarded("#g[0]", S("north"), "indexed-inner-list");
        Ensure(
            Py.Equal(await MarkNow(), S("indexed-inner-list")),
            "contains(grid[0], 'north') did not apply although grid[0] holds 'north'");

        got = await RefusedGuard("#g[1]", S("north"), "wrong-inner-list");
        Ensure(got == ConditionFailed, $"contains(grid[1], 'north'): expected {Py.Repr(ConditionFailed)}, got {Py.Repr(got)}");
        Ensure(Py.Equal(await MarkNow(), S("indexed-inner-list")), "a failed contains() on grid[1] moved the mark");
    }
}
