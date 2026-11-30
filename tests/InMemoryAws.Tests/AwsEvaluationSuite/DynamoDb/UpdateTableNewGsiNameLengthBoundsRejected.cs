// Translated from behavioral/dynamodb/check_update_table_new_gsi_name_length_bounds_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-new-gsi-name-length-bounds-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableNewGsiNameLengthBoundsRejected
{
    private const string Check = "update-table-new-gsi-name-length-bounds-rejected";

    // A new index backfills before it turns ACTIVE, and the table cannot be deleted meanwhile.
    private const double IndexWaitSeconds = 1500.0;
    private const double TeardownWaitSeconds = 800.0;

    /// <summary>Delete <paramref name="name"/> once it is ACTIVE and wait until it is gone; absent already is fine.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        string? status;
        try
        {
            status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
        }
        catch (ResourceNotFoundException)
        {
            return;
        }

        if (status != "DELETING")
        {
            await Settled(ddb, name, TeardownWaitSeconds);
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
            await ddb.DeleteTableAsync(name);
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>DescribeTable once the table and every index on it are ACTIVE.</summary>
    private static async Task<TableDescription> Settled(IAmazonDynamoDB ddb, string table, double waitSeconds = IndexWaitSeconds)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(waitSeconds);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(table)).Table;
            var statuses = (desc.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value).ToList();
            if (desc.TableStatus?.Value == "ACTIVE" && statuses.All(s => s == "ACTIVE"))
            {
                return desc;
            }

            Ensure(FidelityTime.UtcNow < deadline, $"table {Py.Repr(desc.TableStatus)} with index states {Py.Repr(statuses)} did not settle");
            await FidelityTime.Delay(TimeSpan.FromSeconds(statuses.Count == 0 ? 2 : 20));
        }
    }

    private static List<GlobalSecondaryIndexUpdate> NewIndex(string name) =>
    [
        new GlobalSecondaryIndexUpdate
        {
            Create = new CreateGlobalSecondaryIndexAction
            {
                IndexName = name,
                KeySchema = [new("shelf", KeyType.HASH)],
                Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
            },
        },
    ];

    /// <summary>Poll the index until its eventually consistent view returns the shelf item.</summary>
    private static async Task<List<Dictionary<string, AttributeValue>>> QueryIndex(IAmazonDynamoDB ddb, string table, string index)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var items = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = table,
                IndexName = index,
                KeyConditionExpression = "shelf = :s",
                ExpressionAttributeValues = Item((":s", S("top"))),
            })).Items ?? [];
            if (items.Count > 0 || FidelityTime.UtcNow > deadline)
            {
                return items;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// UpdateTable refuses to create a global secondary index whose name is 2 or 256 characters
    /// long and adds none, and builds a queryable index whose name is exactly 255 characters.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-new-gsi-name-length-bounds-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        // The SDK enforces the minimum name length itself; this client lets the service answer.
        var wire = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsiname-");
        List<AttributeDefinition> Attrs() => [new("pk", ScalarAttributeType.S), new("shelf", ScalarAttributeType.S)];
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new("pk", KeyType.HASH)],
            AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        await Settled(ddb, table);
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("pk", S("box-1")), ("shelf", S("top"))) });

        const string shortName = "ix";
        var longest = new string('g', 255);
        var tooLong = new string('g', 256);
        var got = await DynamoDbTableChecks.RefusalOf(
            () => wire.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Attrs(), GlobalSecondaryIndexUpdates = NewIndex(shortName) }),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{shortName}' at"
            + " 'globalSecondaryIndexUpdates.1.member.create.indexName' failed to satisfy constraint:"
            + " Member must have length greater than or equal to 3");
        Ensure(got == want, $"a 2-character index name gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        got = await DynamoDbTableChecks.RefusalOf(
            () => wire.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Attrs(), GlobalSecondaryIndexUpdates = NewIndex(tooLong) }),
            answer => $"the request was expected to be refused but was accepted: {answer}");
        want = (
            "ValidationException",
            $"1 validation error detected: Value '{tooLong}' at"
            + " 'globalSecondaryIndexUpdates.1.member.create.indexName' failed to satisfy constraint:"
            + " Member must have length less than or equal to 255");
        Ensure(got == want, $"a 256-character index name gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var after = await Settled(ddb, table);
        Ensure(after.GlobalSecondaryIndexes is not { Count: > 0 },
            $"refused updates still left indexes {Py.Repr(after.GlobalSecondaryIndexes?.Select(g => g.IndexName).ToList())}");

        await ddb.UpdateTableAsync(new UpdateTableRequest { TableName = table, AttributeDefinitions = Attrs(), GlobalSecondaryIndexUpdates = NewIndex(longest) });
        var final = await Settled(ddb, table);
        var names = (final.GlobalSecondaryIndexes ?? []).Select(g => g.IndexName).ToList();
        Ensure(names.SequenceEqual([longest]),
            $"the table lists indexes of {Py.Repr(names.Select(n => n.Length).ToList())} characters, expected one of 255");
        var items = await QueryIndex(ddb, table, longest);
        Ensure(Py.Equal(items, new[] { Item(("pk", S("box-1")), ("shelf", S("top"))) }),
            $"querying the 255-character index returned {Py.Repr(items)}");
    }
}
