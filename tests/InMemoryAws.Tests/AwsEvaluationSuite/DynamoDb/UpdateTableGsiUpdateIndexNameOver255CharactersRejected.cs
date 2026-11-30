// Translated from behavioral/dynamodb/check_update_table_gsi_update_index_name_over_255_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-gsi-update-index-name-over-255-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableGsiUpdateIndexNameOver255CharactersRejected
{
    private const string Check = "update-table-gsi-update-index-name-over-255-characters-rejected";

    /// <summary>Delete <paramref name="name"/> once it is ACTIVE and wait until DescribeTable no longer finds it.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            await Settled(ddb, name, _ => true);
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 150);
    }

    /// <summary>Poll until the table and every index are ACTIVE and <paramref name="holds"/>(table); return the table.</summary>
    private static async Task<TableDescription> Settled(IAmazonDynamoDB ddb, string name, Func<TableDescription, bool> holds, double budgetSeconds = 600)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var t = (await ddb.DescribeTableAsync(name)).Table;
            List<string?> statuses = [t.TableStatus?.Value, .. (t.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value)];
            if (statuses.All(s => s == "ACTIVE") && holds(t))
            {
                return t;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table did not settle; statuses {Py.Repr(statuses)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static (string, long?, long?) GsiCapacity(TableDescription table)
    {
        var gsis = table.GlobalSecondaryIndexes ?? [];
        Ensure(gsis.Count == 1, $"expected exactly one index, the table lists {gsis.Count}");
        var tp = gsis[0].ProvisionedThroughput;
        return (gsis[0].IndexName, tp.ReadCapacityUnits, tp.WriteCapacityUnits);
    }

    private static Task<UpdateTableResponse> UpdateIndex(IAmazonDynamoDB ddb, string table, string index) =>
        ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            GlobalSecondaryIndexUpdates =
            [
                new GlobalSecondaryIndexUpdate
                {
                    Update = new UpdateGlobalSecondaryIndexAction
                    {
                        IndexName = index,
                        ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 2, WriteCapacityUnits = 2 },
                    },
                },
            ],
        });

    /// <summary>
    /// UpdateTable refuses a GSI Update whose IndexName is 256 characters, leaving the index's
    /// throughput unchanged, while the same Update naming the index's own 255-character name applies.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-gsi-update-index-name-over-255-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-gsiname-");
        var index = ("ix" + new string('q', 253))[..255];
        Ensure(index.Length == 255, $"index name length {index.Length}");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S), new("region", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            BillingMode = BillingMode.PROVISIONED,
            ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = index,
                    KeySchema = [new("region", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                    ProvisionedThroughput = new ProvisionedThroughput { ReadCapacityUnits = 1, WriteCapacityUnits = 1 },
                },
            ],
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => DropTable(ddb, table));
        var before = await Settled(ddb, table, _ => true);
        Ensure(GsiCapacity(before) == (index, 1, 1),
            $"the created index read back as {Py.Repr(GsiCapacity(before))}, expected its name with 1/1");

        var tooLong = index + "q";
        var got = await DynamoDbTableChecks.RefusalOf(() => UpdateIndex(ddb, table, tooLong),
            answer => $"the update was expected to be refused but returned {answer}");
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '{tooLong}' at "
            + "'globalSecondaryIndexUpdates.1.member.update.indexName' failed to satisfy constraint: "
            + "Member must have length less than or equal to 255");
        Ensure(got == want, $"a 256-character IndexName gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var unchanged = (await ddb.DescribeTableAsync(table)).Table;
        Ensure(unchanged.TableStatus?.Value == "ACTIVE",
            $"the refused update left the table {Py.Repr(unchanged.TableStatus)}, expected 'ACTIVE'");
        Ensure(GsiCapacity(unchanged) == (index, 1, 1),
            $"after the refusal the index reads {Py.Repr(GsiCapacity(unchanged))}, expected 1/1");

        await UpdateIndex(ddb, table, index);
        var after = await Settled(ddb, table, t => GsiCapacity(t) is (_, 2, 2));
        Ensure(GsiCapacity(after) == (index, 2, 2),
            $"the 255-character Update left the index at {Py.Repr(GsiCapacity(after))}, expected 2/2");
        var baseTp = after.ProvisionedThroughput;
        Ensure(baseTp.ReadCapacityUnits == 1 && baseTp.WriteCapacityUnits == 1,
            $"the index update changed the base table throughput to {Py.Repr((baseTp.ReadCapacityUnits, baseTp.WriteCapacityUnits))}");
    }
}
