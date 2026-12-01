// Translated from behavioral/dynamodb/check_update_if_not_exists_binary_set_path_keeps_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-if-not-exists-binary-set-path-keeps-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateIfNotExistsBinarySetPathKeepsMembers
{
    private const string Check = "update-if-not-exists-binary-set-path-keeps-members";

    private static readonly byte[][] Held = [[0x01, 0x02, 0x03], [0x80]];
    private static readonly byte[][] Default = [[0x09]];

    /// <summary>
    /// if_not_exists on a Binary Set path keeps the stored members whatever the default's type,
    /// and an absent path takes the Binary Set default, which later ADDs merge into.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-if-not-exists-binary-set-path-keeps-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var tableName = FidelityContext.UniqueName("sim2real-ine-bs-");
        await ddb.CreateKeyedTable(tableName, "owner", Check);
        ctx.OnCleanup(DropTable(ddb, tableName));
        await ddb.WaitForTableExists(tableName, delaySeconds: 2, maxAttempts: 120);

        var key = Item(("owner", S("device-3")));
        await ddb.PutItemAsync(tableName, Item(("owner", S("device-3")), ("digests", BS(Held))));
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tableName,
            Key = key,
            UpdateExpression =
                "SET digests = if_not_exists(digests, :bin), " +
                "mirror = if_not_exists(digests, :txt), " +
                "spare = if_not_exists(spare, :bin)",
            ExpressionAttributeValues = Item((":bin", BS(Default)), (":txt", SS("text"))),
        });
        var item = (await ddb.ConsistentItem(tableName, key))!;
        foreach (var attr in new[] { "digests", "mirror" })
        {
            var types = Sorted(Py.Boto(item[attr]).Keys);
            Ensure(Py.Equal(types, new[] { "BS" }), $"{attr} is typed {Py.Repr(types)}, not BS");
            Ensure(
                Py.Equal(SortedBytes(item[attr].BS), SortedBytes(Held)),
                $"{attr} holds {Py.Repr(SortedBytes(item[attr].BS))}; the stored members were {Py.Repr(SortedBytes(Held))}");
        }

        Ensure(
            Py.Equal(item.GetValueOrDefault("spare"), BS(Default)),
            $"the absent path was not seeded with the Binary Set default: {Py.Repr(item.GetValueOrDefault("spare"))}");

        // The seeded default is a real Binary Set: an ADD merges into it.
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = tableName,
            Key = key,
            UpdateExpression = "ADD spare :extra",
            ExpressionAttributeValues = Item((":extra", BS([0x0a]))),
        });
        var spare = (await ddb.ConsistentItem(tableName, key))!["spare"];
        Ensure(
            Py.Equal(Sorted(Py.Boto(spare).Keys), new[] { "BS" })
                && Py.Equal(SortedBytes(spare.BS), new byte[][] { [0x09], [0x0a] }),
            $"ADD into the seeded set produced {Py.Repr(spare)}");
    }
}
