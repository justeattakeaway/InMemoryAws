// Translated from behavioral/dynamodb/check_update_remove_nested_list_indexes_shifts_each_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-remove-nested-list-indexes-shifts-each-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateRemoveNestedListIndexesShiftsEachList
{
    private const string Check = "update-remove-nested-list-indexes-shifts-each-list";

    /// <summary>
    /// REMOVE on list indexes reached through a map key and through an outer list index deletes
    /// each element and closes the gap in its own list; overlapping index paths are refused.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-remove-nested-list-indexes-shifts-each-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-rmnest-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)),
            status => $"table not ACTIVE before the deadline: {Py.Repr(status)}");

        var key = Item(("doc", S("layout")));
        await ddb.PutItemAsync(table, Item(
            ("doc", S("layout")),
            ("shelf", M(("bins", Lst("n0", "n1", "n2", "n3")))),
            ("grid", L(Lst("r0c0", "r0c1", "r0c2"), Lst("r1c0", "r1c1")))));

        async Task<Dictionary<string, object?>> Read()
        {
            var item = (await ddb.ConsistentItem(table, key))!;
            return item.ToDictionary(e => e.Key, e => Plain(e.Value), StringComparer.Ordinal);
        }

        var old = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE shelf.bins[1], shelf.bins[3], grid[0][2], grid[1][0]",
            ReturnValues = ReturnValue.ALL_OLD,
        })).Attributes;
        Ensure(
            Py.Equal(Plain(old["grid"]), new[] { new[] { "r0c0", "r0c1", "r0c2" }, new[] { "r1c0", "r1c1" } }),
            $"ALL_OLD reported grid as {Py.Repr(Plain(old["grid"]))}, not the pre-update value");
        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["doc"] = "layout",
            ["shelf"] = new Dictionary<string, object?> { ["bins"] = new[] { "n0", "n2" } },
            ["grid"] = new[] { new[] { "r0c0", "r0c1" }, new[] { "r1c1" } },
        };
        var got = await Read();
        Ensure(Py.Equal(got, want), $"after the nested REMOVE the item is {Py.Repr(got)}, expected {Py.Repr(want)}");

        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "REMOVE grid[0], grid[0][1]",
            }),
            answer => $"the update should have been refused; it returned {answer}")).CodeAndMessage();
        const string overlap =
            "1 validation error detected: Invalid UpdateExpression: Two document paths overlap with each other; must remove or " +
            "rewrite one of these paths; path one: [grid, [0]], path two: [grid, [0], [1]]";
        Ensure(
            Py.Equal((code, message), ("ValidationException", overlap)),
            $"overlapping REMOVE paths answered {Py.Repr(code)}: {Py.Repr(message)}; expected {Py.Repr(overlap)}");
        var unchanged = await Read();
        Ensure(Py.Equal(unchanged, want), $"the refused REMOVE changed the item to {Py.Repr(unchanged)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE grid[0]",
        });
        var last = await Read();
        Ensure(
            Py.Equal(last["grid"], new[] { new[] { "r1c1" } }),
            $"removing a whole inner list left grid as {Py.Repr(last["grid"])}, expected [['r1c1']]");
    }

    /// <summary>The check's <c>_plain</c>: a list/map/string value as plain values, so whole documents compare at once.</summary>
    private static object? Plain(AttributeValue value)
    {
        if (value.L is not null)
        {
            return value.L.Select(Plain).ToList();
        }

        if (value.M is not null)
        {
            return value.M.ToDictionary(e => e.Key, e => Plain(e.Value), StringComparer.Ordinal);
        }

        var kind = Py.Boto(value).Keys.FirstOrDefault();
        Ensure(kind == "S", $"unexpected attribute type {Py.Repr(kind)} in {Py.Repr(value)}");
        return value.S;
    }

    /// <summary>The check's <c>_lst</c>: a List of Strings.</summary>
    private static AttributeValue Lst(params string[] names) => L([.. names.Select(S)]);
}
