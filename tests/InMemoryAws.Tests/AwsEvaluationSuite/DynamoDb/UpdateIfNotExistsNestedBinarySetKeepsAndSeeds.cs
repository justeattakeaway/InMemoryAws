// Translated from behavioral/dynamodb/check_update_if_not_exists_nested_binary_set_keeps_and_seeds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-if-not-exists-nested-binary-set-keeps-and-seeds</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateIfNotExistsNestedBinarySetKeepsAndSeeds
{
    private const string Check = "update-if-not-exists-nested-binary-set-keeps-and-seeds";

    /// <summary>
    /// if_not_exists on a Binary Set held in a map member or a list element keeps the stored
    /// members, and seeds the default where that nested path is absent.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-if-not-exists-nested-binary-set-keeps-and-seeds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-inebs-");
        var budgetS = BudgetSeconds(ctx);

        await ddb.CreateKeyedTable(table, "dev", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, budgetS));
        await ddb.UntilActiveWithin(table, budgetS);

        var key = Item(("dev", S("badge-reader")));
        byte[][] keptMap = [[0x11, 0x22], [0x33]];
        byte[][] keptList = [[0xaa], [0xbb, 0xcc]];
        var seed = BS([0x01]);
        await ddb.PutItemAsync(table, Item(
            ("dev", S("badge-reader")),
            ("badge_keys", M(("active_set", BS([.. SortedBytes(keptMap)])))),
            ("slot_list", L(BS([.. SortedBytes(keptList)])))));

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression =
                "SET badge_keys.active_set = if_not_exists(badge_keys.active_set, :seed), " +
                "badge_keys.spare_set = if_not_exists(badge_keys.spare_set, :seed), " +
                "slot_list[0] = if_not_exists(slot_list[0], :seed), " +
                "slot_list[1] = if_not_exists(slot_list[1], :seed)",
            ExpressionAttributeValues = Item((":seed", seed)),
        });

        var item = (await ddb.ConsistentItem(table, key))!;
        var keys = item["badge_keys"].M;
        var slotList = item["slot_list"].L;
        Ensure(
            SameMembers(keys["active_set"], keptMap),
            $"badge_keys.active_set after if_not_exists is {Py.Repr(keys["active_set"])}, expected the stored members");
        Ensure(
            SameMembers(keys["spare_set"], [[0x01]]),
            $"badge_keys.spare_set, absent before, is {Py.Repr(keys["spare_set"])}, expected the seeded default");
        Ensure(slotList.Count == 2, $"slot_list after the update is {Py.Repr(slotList)}, expected two elements");
        Ensure(
            SameMembers(slotList[0], keptList),
            $"slot_list[0] after if_not_exists is {Py.Repr(slotList[0])}, expected the stored members");
        Ensure(
            SameMembers(slotList[1], [[0x01]]),
            $"slot_list[1], absent before, is {Py.Repr(slotList[1])}, expected the seeded default");
        Ensure(
            Py.Equal(Sorted(item.Keys), new[] { "badge_keys", "dev", "slot_list" }),
            $"item attributes are {Py.Repr(Sorted(item.Keys))}");
    }

    /// <summary>The check's <c>_members(attr) == members</c>: a Binary Set with exactly these members.</summary>
    private static bool SameMembers(AttributeValue attr, byte[][] members)
    {
        Ensure(Py.Boto(attr).Keys.SequenceEqual(["BS"]), $"expected a Binary Set value, got {Py.Repr(attr)}");
        return Py.Equal(SortedBytes(attr.BS), SortedBytes(members));
    }
}
