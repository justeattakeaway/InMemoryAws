// Translated from behavioral/dynamodb/check_multi_attribute_gsi_membership_follows_updates_to_one_key_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbBoundedWaits;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.multi-attribute-gsi-membership-follows-updates-to-one-key-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultiAttributeGsiMembershipFollowsUpdatesToOneKeyAttribute
{
    private const string Check = "multi-attribute-gsi-membership-follows-updates-to-one-key-attribute";
    private const string Index = "by-team-season";

    /// <summary>
    /// Removing one partition-key attribute of a multi-attribute GSI drops the item from the index,
    /// changing it moves the item between partitions, and changing a sort-key attribute reorders it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.multi-attribute-gsi-membership-follows-updates-to-one-key-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddbmember-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            AttributeDefinitions =
            [
                new AttributeDefinition("id", ScalarAttributeType.S),
                new AttributeDefinition("team", ScalarAttributeType.S),
                new AttributeDefinition("season", ScalarAttributeType.N),
                new AttributeDefinition("week", ScalarAttributeType.N),
                new AttributeDefinition("venue", ScalarAttributeType.S),
            ],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema =
                    [
                        new KeySchemaElement("team", KeyType.HASH),
                        new KeySchemaElement("season", KeyType.HASH),
                        new KeySchemaElement("week", KeyType.RANGE),
                        new KeySchemaElement("venue", KeyType.RANGE),
                    ],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        Task Put(string id, string season, string week) => ddb.PutItemAsync(table, Item(
            ("id", S(id)), ("team", S("otters")), ("season", N(season)),
            ("week", N(week)), ("venue", S("home"))));

        Task UntilMembers(string season, (string, string)[] want, string what) =>
            UntilIndexed(ctx, () => Members(ddb, table, "otters", season), m => m.SequenceEqual(want), what);

        Task Update(string expression, Dictionary<string, AttributeValue>? values = null) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table, Key = Item(("id", S("match-1"))), UpdateExpression = expression, ExpressionAttributeValues = values,
        });

        await Put("match-1", "2024", "5");
        await Put("match-2", "2025", "3");
        await Put("match-3", "2025", "7");
        await UntilMembers("2024", [("match-1", "5")], "match-1 appearing in the 2024 partition");
        await UntilMembers("2025", [("match-2", "3"), ("match-3", "7")], "the 2025 partition holding two items");

        await Update("REMOVE season");
        await UntilMembers("2024", [], "match-1 leaving the index once season is removed");
        var stored = (await ddb.ConsistentItem(table, Item(("id", S("match-1")))))!;
        Ensure(
            !stored.ContainsKey("season") && Py.Equal(stored["team"], S("otters")),
            $"the base item after REMOVE season reads {Py.Repr(stored)}");
        var still = await Members(ddb, table, "otters", "2025");
        Ensure(still.SequenceEqual([("match-2", "3"), ("match-3", "7")]), $"the 2025 partition changed to {Py.Repr(still)}");

        // Restoring the attribute puts the item back in its partition, so the move below starts there.
        await Update("SET season = :s", Item((":s", N("2024"))));
        await UntilMembers("2024", [("match-1", "5")], "match-1 returning to the 2024 partition once season is set again");

        // Changing the partition-key attribute moves the item: it joins 2025 between its peers.
        await Update("SET season = :s", Item((":s", N("2025"))));
        await UntilMembers("2025", [("match-2", "3"), ("match-1", "5"), ("match-3", "7")], "match-1 joining the 2025 partition in week order");
        await UntilMembers("2024", [], "match-1 leaving the 2024 partition after season changes");

        // Changing a sort-key attribute reorders the item within its partition.
        await Update("SET week = :w", Item((":w", N("9"))));
        await UntilMembers(
            "2025",
            [("match-2", "3"), ("match-3", "7"), ("match-1", "9")],
            "match-1 moving to the end of the 2025 partition after week changes");
    }

    /// <summary>(id, week) pairs in the index partition (team, season), in index order.</summary>
    private static async Task<List<(string Id, string Week)>> Members(IAmazonDynamoDB ddb, string table, string team, string season)
    {
        var output = new List<(string, string)>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var page = await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = Index,
                KeyConditionExpression = "team = :t AND season = :s",
                ExpressionAttributeValues = Item((":t", S(team)), (":s", N(season))),
                ExclusiveStartKey = start,
            });
            output.AddRange(page.Items.Select(i => (i["id"].S, i["week"].N)));
            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                return output;
            }
        }
    }
}
